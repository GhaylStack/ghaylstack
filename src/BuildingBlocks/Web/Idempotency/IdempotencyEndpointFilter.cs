using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace GhaylStack.Framework.Web.Idempotency;

public sealed partial class IdempotencyEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(next);

        var http = context.HttpContext;
        var services = http.RequestServices;
        var settings = services.GetService<IOptions<IdempotencyOptions>>()?.Value ?? new IdempotencyOptions();
        var header = http.Request.Headers[settings.HeaderName];
        var key = header.ToString();
        if (string.IsNullOrWhiteSpace(key))
        {
            return await next(context).ConfigureAwait(false);
        }

        if (header.Count != 1 || key.Length > settings.MaxKeyLength)
        {
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                title: "Invalid Idempotency-Key", instance: http.Request.Path);
        }

        var cacheKey = RequestIdentity.Key(http, key);
        var log = services.GetService<ILogger<IdempotencyEndpointFilter>>() ?? NullLogger<IdempotencyEndpointFilter>.Instance;
        IDistributedCache? cache;
        try
        {
            cache = services.GetService<IDistributedCache>();
        }
        catch (Exception failure) when (failure is not OperationCanceledException || !http.RequestAborted.IsCancellationRequested)
        {
            ReadFault(log);
            return Unavailable(http);
        }

        if (cacheKey is null || cache is null)
        {
            return Unavailable(http);
        }

        var ttl = http.GetEndpoint()?.Metadata.GetMetadata<IdempotentEndpointMetadata>()?.Ttl ?? settings.DefaultTtl;
        var entry = new ResponseEntry(cache, cacheKey, ttl, log);
        var ct = http.RequestAborted;
        if (await entry.ReplayAsync(http, ct).ConfigureAwait(false) == ReadState.Replayed)
        {
            return Results.Empty;
        }

        ct.ThrowIfCancellationRequested();
        var reservation = new RequestReservation(services, cacheKey, settings.ReservationTtl, log);
        try
        {
            var state = await reservation.TryReserveAsync(ct).ConfigureAwait(false);
            // The first lookup could race a successful write and release by another owner.
            var settled = await entry.ReplayAsync(http, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (settled == ReadState.Replayed)
            {
                return Results.Empty;
            }

            if (state == ReservationState.Busy)
            {
                return Conflict(http);
            }

            if (settled != ReadState.Missing || state != ReservationState.Owned || reservation.Expired)
            {
                return Unavailable(http);
            }

            return await ExecuteAsync(context, next, entry, reservation).ConfigureAwait(false);
        }
        finally
        {
            await reservation.ReleaseAsync().ConfigureAwait(false);
        }
    }

    // Post-commit cache and unlock calls do not use the request cancellation token.
    // A provider-owned cancellation is a dependency failure and must not erase the response.
    private static bool IsRecoverable(Exception failure) =>
        failure is not (OutOfMemoryException or StackOverflowException or AccessViolationException);

    private static IResult Unavailable(HttpContext http)
    {
        http.Response.Headers.RetryAfter = "1";
        return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable, instance: http.Request.Path);
    }

    private static IResult Conflict(HttpContext http)
    {
        const string code = "Idempotency.RequestInProgress";
        var messages = IdempotencyBindings.Messages(http.RequestServices);
        http.Response.Headers.RetryAfter = "1";
        return Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: messages?["Error.Conflict"].Value ?? "Conflict",
            detail: messages?[code].Value ?? "A request with this key is in progress.",
            instance: http.Request.Path,
            extensions: new Dictionary<string, object?> { ["code"] = code });
    }

    private static async ValueTask<object?> ExecuteAsync(
        EndpointFilterInvocationContext context, EndpointFilterDelegate next, ResponseEntry entry, RequestReservation reservation)
    {
        var http = context.HttpContext;
        var response = http.Response;
        var clientToken = http.RequestAborted;
        clientToken.ThrowIfCancellationRequested();
        var body = response.Body;
        var start = body.CanSeek ? body.Position : -1;
        var replaced = new List<int>();
        using var output = new MemoryStream();
        try
        {
            // RequestDelegateFactory has already bound CancellationToken arguments.
            // Detach those too, but only for the accepted operation.
            http.RequestAborted = CancellationToken.None;
            for (var i = 0; i < context.Arguments.Count; i++)
            {
                if (context.Arguments[i] is CancellationToken token && token == clientToken && token.CanBeCanceled)
                {
                    context.Arguments[i] = CancellationToken.None;
                    replaced.Add(i);
                }
            }

            var value = await next(context).ConfigureAwait(false);
            if (response.HasStarted || response.Body != body || (start >= 0 && body.Position != start))
            {
                // The handler owns the bytes already sent. A null return must not produce another body.
                return value ?? Results.Empty;
            }

            response.Body = output;
            await RenderAsync(http, value).ConfigureAwait(false);
            if (!reservation.Expired && !response.HasStarted && response.StatusCode is >= 200 and < 300)
            {
                await entry.StoreAsync(response, output.ToArray(), reservation).ConfigureAwait(false);
            }
        }
        finally
        {
            http.RequestAborted = clientToken;
            if (response.Body != body)
            {
                response.Body = body;
            }

            foreach (var index in replaced)
            {
                context.Arguments[index] = clientToken;
            }
        }

        // Persistence precedes the first client write, which can fail on disconnect.
        output.Position = 0;
        await output.CopyToAsync(body, clientToken).ConfigureAwait(false);
        return Results.Empty;
    }

    private static async Task RenderAsync(HttpContext http, object? value)
    {
        var response = http.Response;
        switch (value)
        {
            case null:
                return;
            case IResult result:
                await result.ExecuteAsync(http).ConfigureAwait(false);
                break;
            case string text:
                response.ContentType ??= "text/plain; charset=utf-8";
                await response.WriteAsync(text, CancellationToken.None).ConfigureAwait(false);
                break;
            default:
                await response.WriteAsJsonAsync(value, value.GetType(), cancellationToken: CancellationToken.None)
                    .ConfigureAwait(false);
                break;
        }

        await response.BodyWriter.FlushAsync(CancellationToken.None).ConfigureAwait(false);
    }

    private static class RequestIdentity
    {
        internal static string? Key(HttpContext http, string key)
        {
            var (tenant, caller, authenticated) = IdempotencyBindings.Resolve(http);
            if (authenticated && string.IsNullOrWhiteSpace(caller))
            {
                // An unidentified authenticated principal cannot safely share an anonymous response.
                return null;
            }

            if (string.IsNullOrWhiteSpace(tenant))
            {
                tenant = null;
            }

            var request = http.Request;
            var pattern = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            var route = pattern ?? request.Path.Value ?? string.Empty;
            var values = request.RouteValues
                .Where(static item => item.Value is not null)
                .OrderBy(static item => item.Key, StringComparer.Ordinal)
                .Select(static item => new KeyValuePair<string, string>(item.Key,
                    Convert.ToString(item.Value, CultureInfo.InvariantCulture) ?? string.Empty))
                .ToArray();

            if (Ambiguous(tenant, caller, request.Method, route, pattern is null, key, values))
            {
                // This key has zero separators after the tenant. Legacy keys always have at least
                // three, so even a caller supplying a literal version marker cannot forge this shape.
                var fields = new { tenant, caller, request.Method, route, values, key };
                var bytes = JsonSerializer.SerializeToUtf8Bytes(fields);
                var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
                var scope = tenant?.Contains(':', StringComparison.Ordinal) == true
                    ? Convert.ToHexStringLower(Encoding.UTF8.GetBytes(tenant))
                    : tenant ?? "global";
                return IdempotencyBindings.Entry(scope, "~v2~" + digest);
            }

            if (values.Length > 0)
            {
                route += "[" + string.Join('&', values.Select(static value => $"{value.Key}={value.Value}")) + "]";
            }

            return IdempotencyBindings.Entry(tenant ?? "global", $"{caller ?? "anon"}:{request.Method}:{route}:{key}");
        }

        private static bool Ambiguous(
            string? tenant, string? caller, string method, string route, bool rawPath, string key,
            KeyValuePair<string, string>[] values) =>
            tenant is "global" || caller is "anon" || tenant?.Contains(':', StringComparison.Ordinal) == true || caller?.Contains(':', StringComparison.Ordinal) == true
            || method.Contains(':', StringComparison.Ordinal) || key.Contains(':', StringComparison.Ordinal) || (rawPath && route.Contains(':', StringComparison.Ordinal))
            || route.IndexOfAny(['[', ']']) >= 0
            || values.Any(static part => Delimited(part.Key) || Delimited(part.Value));

        private static bool Delimited(string value) => value.IndexOfAny(['&', '=', '[', ']', ':']) >= 0;
    }

    private enum ReadState { Missing, Replayed, Unavailable }

    private enum ReservationState { Owned, Busy, Unavailable }

    private sealed class RequestReservation(
        IServiceProvider services, string cacheKey, TimeSpan lifetime, ILogger log)
    {
        private sealed class Lease(TimeProvider clock, TimeSpan ttl)
        {
            private readonly long _started = clock.GetTimestamp();
            internal bool Expired => clock.GetElapsedTime(_started) >= ttl;
        }

        // Retained leases contain no request services or response bodies.
        private static readonly ConcurrentDictionary<string, Lease> Local = new(StringComparer.Ordinal);
        private static int _requests;
        private readonly string _name = IdempotencyBindings.Prefix(services) + "lock:" + cacheKey;
        private readonly string _owner = Guid.NewGuid().ToString("N");
        private readonly TimeProvider _clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        private Lease? _lease;
        private IDatabase? _database;
        private bool _owned;

        internal bool Expired => _lease is null || _lease.Expired;

        internal async Task<ReservationState> TryReserveAsync(CancellationToken ct)
        {
            try
            {
                _database = services.GetService<IConnectionMultiplexer>()?.GetDatabase();
                if (_database is null && IdempotencyBindings.ExpectsRedis(services))
                {
                    ReservationFault(log);
                    return ReservationState.Unavailable;
                }

                _lease = new Lease(_clock, lifetime);
                _owned = _database is null
                    ? TryLocal(_lease)
                    : await _database.LockTakeAsync(_name, _owner, lifetime).ConfigureAwait(false);
                return _owned ? ReservationState.Owned : ReservationState.Busy;
            }
            catch (Exception failure) when (failure is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                ReservationFault(log);
                return ReservationState.Unavailable;
            }
        }

        private bool TryLocal(Lease lease)
        {
            if (Interlocked.Increment(ref _requests) % 128 == 0)
            {
                foreach (var entry in Local)
                {
                    if (entry.Value.Expired)
                    {
                        Local.TryRemove(entry);
                    }
                }
            }

            while (!Local.TryAdd(_name, lease))
            {
                if (!Local.TryGetValue(_name, out var current))
                {
                    continue;
                }

                if (!current.Expired)
                {
                    return false;
                }

                if (Local.TryUpdate(_name, lease, current))
                {
                    return true;
                }
            }

            return true;
        }

        internal async Task RetainAsync(TimeSpan ttl)
        {
            // A successful operation may have committed. A missing cache value must not
            // immediately make that key available for another mutation.
            _owned = false;
            if (_database is null && _lease is not null)
            {
                if (!Local.TryUpdate(_name, new Lease(_clock, ttl), _lease))
                {
                    RetentionFault(log);
                }

                return;
            }

            try
            {
                if (_database is null || !await _database.LockExtendAsync(_name, _owner, ttl).ConfigureAwait(false))
                {
                    RetentionFault(log);
                }
            }
            catch (Exception failure) when (IsRecoverable(failure))
            {
                // Do not release a reservation whose extension could not be confirmed.
                RetentionFault(log);
            }
        }

        internal async ValueTask ReleaseAsync()
        {
            if (!_owned || _lease is null)
            {
                return;
            }

            if (_database is null)
            {
                Local.TryRemove(new KeyValuePair<string, Lease>(_name, _lease));
                return;
            }

            try
            {
                await _database.LockReleaseAsync(_name, _owner).ConfigureAwait(false);
            }
            catch (Exception failure) when (IsRecoverable(failure))
            {
                ReleaseFault(log);
            }
        }
    }

    private sealed class ResponseEntry(IDistributedCache cache, string key, TimeSpan ttl, ILogger log)
    {
        internal async ValueTask<ReadState> ReplayAsync(HttpContext http, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var (entry, available) = await ReadAsync(ct).ConfigureAwait(false);
            if (entry is null)
            {
                return available ? ReadState.Missing : ReadState.Unavailable;
            }

            ct.ThrowIfCancellationRequested();
            var response = http.Response;
            response.StatusCode = entry.StatusCode;
            response.ContentType = entry.ContentType;
            foreach (var (name, value) in entry.Headers)
            {
                if (Allowed(name) && !string.IsNullOrEmpty(value) && !value.Any(char.IsControl))
                {
                    response.Headers[name] = value;
                }
            }

            response.Headers["Idempotency-Replayed"] = "true";
            await response.Body.WriteAsync(entry.Body, ct).ConfigureAwait(false);
            return ReadState.Replayed;
        }

        private async ValueTask<(CachedIdempotentResponse? Entry, bool Available)> ReadAsync(CancellationToken ct)
        {
            try
            {
                var bytes = await cache.GetAsync(key, ct).ConfigureAwait(false);
                if (bytes is null)
                {
                    return (null, true);
                }

                var item = JsonSerializer.Deserialize<CachedIdempotentResponse>(bytes, JsonSerializerOptions.Web);
                var valid = item is { StatusCode: >= 200 and < 300, Body: not null, Headers: not null }
                    && item.ContentType?.Any(char.IsControl) != true;
                return (valid ? item : null, true);
            }
            catch (JsonException)
            {
                return (null, true);
            }
            catch (Exception failure) when (failure is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                ReadFault(log);
                return (null, false);
            }
        }

        internal async Task StoreAsync(HttpResponse response, byte[] body, RequestReservation reservation)
        {
            var headers = response.Headers.Where(static field => Allowed(field.Key))
                .ToDictionary(static field => field.Key, static field => field.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            var result = new CachedIdempotentResponse
            {
                StatusCode = response.StatusCode,
                ContentType = response.ContentType,
                Body = body,
                Headers = headers
            };

            try
            {
                var bytes = JsonSerializer.SerializeToUtf8Bytes(result, JsonSerializerOptions.Web);
                var options = new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = ttl };
                await cache.SetAsync(key, bytes, options, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception failure) when (IsRecoverable(failure))
            {
                WriteFault(log);
                await reservation.RetainAsync(ttl).ConfigureAwait(false);
            }
        }

        private static bool Allowed(string name) =>
            name.Equals("Location", StringComparison.OrdinalIgnoreCase)
            || name.Equals("ETag", StringComparison.OrdinalIgnoreCase);
    }

    [LoggerMessage(1, LogLevel.Warning, "Idempotency coordination unavailable. No new operation will be started.")]
    private static partial void ReservationFault(ILogger logger);

    [LoggerMessage(2, LogLevel.Warning, "Could not release an idempotency reservation. It will expire automatically.")]
    private static partial void ReleaseFault(ILogger logger);

    [LoggerMessage(3, LogLevel.Warning, "Could not read the idempotency response cache.")]
    private static partial void ReadFault(ILogger logger);

    [LoggerMessage(4, LogLevel.Warning, "Could not persist an idempotency response.")]
    private static partial void WriteFault(ILogger logger);

    [LoggerMessage(5, LogLevel.Warning, "The idempotency reservation extension could not be confirmed.")]
    private static partial void RetentionFault(ILogger logger);
}
