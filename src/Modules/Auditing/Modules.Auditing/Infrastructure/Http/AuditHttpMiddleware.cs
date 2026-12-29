using GhaylStack.Framework.Shared.Auditing;
using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace GhaylStack.Modules.Auditing;

public sealed partial class AuditHttpMiddleware(RequestDelegate next, AuditHttpOptions opts, IAuditPublisher publisher)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var exclusion = ctx.GetEndpoint()?.Metadata.GetMetadata<NoAuditAttribute>();
        if (exclusion is { BodyOnly: false } || Skip(ctx.Request))
        {
            await next(ctx).ConfigureAwait(false);
            return;
        }

        var token = ctx.RequestAborted;
        var mask = opts.CaptureBodies && exclusion is null
            ? ctx.RequestServices?.GetService<IAuditMaskingService>()
            : null;
        var request = await RequestAsync(ctx, mask, token).ConfigureAwait(false);
        var original = ctx.Response.Body;
        using var observed = mask is not null && opts.MaxResponseBytes > 0
            ? new ResponseCopy(original, ctx.Response, opts)
            : null;
        if (observed is not null)
        {
            ctx.Response.Body = observed;
        }

        long started = Stopwatch.GetTimestamp();
        try
        {
            await next(ctx).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            await ObserveFailureAsync(ctx, ex, token).ConfigureAwait(false);
            throw;
        }
        finally
        {
            if (observed is not null)
            {
                ctx.Response.Body = original;
            }
        }

        int elapsed = (int)Math.Min(int.MaxValue, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        token.ThrowIfCancellationRequested();
        var response = Mask(ctx, mask, observed?.Preview() ?? default);
        int masked = request.Masked + response.Masked;
        var tags = masked > 0 ? AuditTag.PiiMasked : AuditTag.None;
        if (ctx.Items.TryGetValue(HttpContextItemKeys.QuotaRejected, out var rejected) && rejected is true)
        {
            tags |= AuditTag.OutOfQuota;
        }

        if (masked > 0 && ctx.RequestServices?.GetService<ILogger<AuditHttpMiddleware>>() is { } logger)
        {
            MaskedFields(logger, masked);
        }

        var activity = Audit.ForActivity(ActivityKind.Http, ctx.Request.Path.Value ?? string.Empty)
            .WithActivityResult(ctx.Response.StatusCode, elapsed, opts.CaptureBodies ? BodyCapture.Both : BodyCapture.None,
                request.Bytes, response.Bytes, request.Content, response.Content)
            .WithTags(tags);
        await Contextualize(ctx, activity).WriteAsync(token).ConfigureAwait(false);
    }

    private bool Skip(HttpRequest request) =>
        opts.ExcludePathStartsWith.Any(prefix => request.Path.Value?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true)
        || request.Headers.Accept.Any(value => value?.Contains("text/event-stream", StringComparison.OrdinalIgnoreCase) == true);

    private async Task<Observation> RequestAsync(HttpContext ctx, IAuditMaskingService? mask, CancellationToken ct)
    {
        if (mask is null || !ContentTypeHelper.IsJsonLike(ctx.Request.ContentType, opts.AllowedContentTypes))
        {
            return default;
        }

        var read = await HttpBodyReader.ReadRequestCoreAsync(ctx, opts.MaxRequestBytes, allowText: false, ct).ConfigureAwait(false);
        return Mask(ctx, mask, read);
    }

    private static Observation Mask(
        HttpContext context, IAuditMaskingService? service, (object? preview, int size) body)
    {
        if (body.preview is null || service is null)
        {
            return new Observation(null, body.size, 0);
        }

        try
        {
            var result = service.ApplyMasking(body.preview);
            return new Observation(result.Payload, body.size, result.MaskedFieldCount);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or OperationCanceledException))
        {
            if (context.RequestServices?.GetService<ILogger<AuditHttpMiddleware>>() is { } logger)
            {
                PreviewRejected(logger);
            }

            return new Observation(null, body.size, 0);
        }
    }

    private async Task ObserveFailureAsync(HttpContext ctx, Exception error, CancellationToken ct)
    {
        try
        {
            var severity = ExceptionSeverityClassifier.Classify(error);
            if (severity >= opts.MinExceptionSeverity)
            {
                var failure = Audit.ForException(error, ExceptionArea.Api, ctx.Request.Path.Value, severity);
                await Contextualize(ctx, failure).WriteAsync(ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The original downstream exception is the one the application's error handler must see.
            if (ctx.RequestServices?.GetService<ILogger<AuditHttpMiddleware>>() is { } logger)
            {
                ObservationFailed(logger);
            }
        }
    }

    private Audit.Builder Contextualize(HttpContext ctx, Audit.Builder builder)
    {
        var scope = publisher.CurrentScope;
        return builder.WithTenant(scope.TenantId)
            .WithUser(scope.UserId, scope.UserName)
            .WithCorrelation(scope.CorrelationId ?? ctx.TraceIdentifier)
            .WithRequestId(scope.RequestId ?? ctx.TraceIdentifier)
            .WithSource(AuditSourceResolver.Resolve(ctx));
    }

    private readonly record struct Observation(object? Content, int Bytes, int Masked);

    // The host owns the destination. Write through immediately and retain at most the configured prefix plus a sentinel.
    private sealed class ResponseCopy(Stream destination, HttpResponse response, AuditHttpOptions options) : Stream
    {
        private readonly MemoryStream _prefix = new();
        private readonly int _capacity = HttpBodyReader.Capacity(options.MaxResponseBytes);
        private bool _eligible = true;

        internal (object? preview, int size) Preview() =>
            _eligible && ContentTypeHelper.IsJsonLike(response.ContentType, options.AllowedContentTypes)
                ? HttpBodyReader.Decode(_prefix, options.MaxResponseBytes, allowText: false)
                : default;

        private void Remember(ReadOnlySpan<byte> bytes)
        {
            int remaining = _capacity - (int)_prefix.Length;
            if (!_eligible || remaining == 0 || bytes.IsEmpty)
            {
                return;
            }

            _eligible = ContentTypeHelper.IsJsonLike(response.ContentType, options.AllowedContentTypes);
            if (_eligible)
            {
                _prefix.Write(bytes[..Math.Min(bytes.Length, remaining)]);
            }
        }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            destination.Write(buffer);
            Remember(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await destination.WriteAsync(buffer, cancellationToken).ConfigureAwait(false);
            Remember(buffer.Span);
        }

        public override void Flush() => destination.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => destination.FlushAsync(cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _prefix.GetBuffer().AsSpan().Clear();
                _prefix.Dispose();
            }

            base.Dispose(disposing);
        }

        public override bool CanWrite => destination.CanWrite;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Masked {Count} fields in HTTP audit previews.")]
    private static partial void MaskedFields(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Omitted an HTTP audit preview after a masking failure.")]
    private static partial void PreviewRejected(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not record an HTTP exception observation.")]
    private static partial void ObservationFailed(ILogger logger);
}
