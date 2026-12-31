using GhaylStack.Framework.Shared.Auditing;
using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using System.Text;
using System.Text.Json;

namespace GhaylStack.Modules.Auditing.Tests.Acceptance;

[Collection("Audit525")]
public sealed class AuditHttpTests
{
    private const string InputLabel = "in-π";
    private const string OutputLabel = "out-λ";
    private const string InvoiceSource = "api.invoices";
    private const int FullLimit = 4096;

    [Theory]
    [InlineData("boolean", StatusCodes.Status201Created, true)]
    [InlineData("boolean", StatusCodes.Status429TooManyRequests, true)]
    [InlineData("missing", StatusCodes.Status429TooManyRequests, false)]
    [InlineData("string", StatusCodes.Status429TooManyRequests, false)]
    [InlineData("false", StatusCodes.Status429TooManyRequests, false)]
    public async Task BothPreviewsAreMaskedAndOnlyBooleanTrueSignalsQuotaRejection(string signal, int status, bool rejected)
    {
        using var exchange = new AuditHttpExchange { Status = status };
        if (signal != "missing")
        {
            exchange.Context.Items[HttpContextItemKeys.QuotaRejected] = signal == "string" ? "true" : signal == "boolean";
        }

        await exchange.RunAsync();
        var activity = exchange.Activity();
        Assert.Equal(BodyCapture.Both, activity.Captured);
        Assert.Equal(exchange.InputLength, activity.RequestSize);
        Assert.Equal(exchange.OutputLength, activity.ResponseSize);
        AssertMasked(activity.RequestPreview, InputLabel);
        AssertMasked(activity.ResponsePreview, OutputLabel);
        var item = exchange.SingleEvent(AuditEventType.Activity);
        Assert.True(item.Tags.HasFlag(AuditTag.PiiMasked));
        Assert.Equal(rejected, item.Tags.HasFlag(AuditTag.OutOfQuota));
        exchange.AssertNoBodyDisclosure();
        exchange.AssertSafeLogs();
    }

    [Theory]
    [InlineData("correlation", "request", false, false, InvoiceSource)]
    [InlineData(null, "request", true, false, "api.invoices.ReadInvoice")]
    [InlineData("correlation", null, false, false, InvoiceSource)]
    [InlineData(null, null, false, true, "api")]
    public async Task ScopeIdentifiersTakePriorityIndependentlyAndSourceUsesRouteMetadata(
        string? correlationId, string? requestId, bool named, bool plain, string expectedSource)
    {
        using var exchange = new AuditHttpExchange { CorrelationId = correlationId, RequestId = requestId };
        if (named)
        {
            SetMetadata(exchange, new EndpointNameMetadata("ReadInvoice"));
        }

        if (plain)
        {
            exchange.Context.Request.Path = "/plain";
        }

        await exchange.RunAsync();
        exchange.Activity();
        exchange.AssertAttribution(exchange.SingleEvent(AuditEventType.Activity), expectedSource);
    }

    [Theory]
    [InlineData("attribute")]
    [InlineData("prefix")]
    [InlineData("stream")]
    public async Task FullExclusionRunsOnceOnTheOriginalStreamAndNeverPublishes(string reason)
    {
        using var exchange = new AuditHttpExchange
        {
            Options = new AuditHttpOptions { ExcludePathStartsWith = { "/aPI/PriVate" } },
        };
        switch (reason)
        {
            case "attribute":
                SetMetadata(exchange, new NoAuditAttribute());
                break;
            case "prefix":
                exchange.Context.Request.Path = "/Api/pRiVaTe/records";
                break;
            case "stream":
                exchange.Context.Request.Headers.Accept = "text/event-stream";
                break;
        }

        await exchange.RunAsync(async http =>
        {
            Assert.Same(exchange.Destination, http.Response.Body);
            await http.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(AuditHttpExchange.Output), http.RequestAborted);
        });
        exchange.AssertDelivered();
        exchange.AssertNoPublication();
    }

    [Theory]
    [InlineData("body-only", BodyCapture.Both)]
    [InlineData("no-masker", BodyCapture.Both)]
    [InlineData("disabled", BodyCapture.None)]
    public async Task MetadataSurvivesWhenNeitherBodyIsEligible(string reason, BodyCapture capture)
    {
        var masker = new SelectiveMasker(rejectInput: true, rejectOutput: true);
        using var exchange = new AuditHttpExchange
        {
            Masker = reason == "no-masker" ? null : masker,
            Options = new AuditHttpOptions { CaptureBodies = reason != "disabled" },
        };
        if (reason == "body-only")
        {
            SetMetadata(exchange, new NoAuditAttribute { BodyOnly = true });
        }

        await exchange.RunAsync();
        var activity = exchange.Activity();
        Assert.Equal(capture, activity.Captured);
        Assert.Equal(0, activity.RequestSize);
        Assert.Equal(0, activity.ResponseSize);
        AssertOmitted(activity.RequestPreview);
        AssertOmitted(activity.ResponsePreview);
        Assert.False(masker.ReceivedPayload);
        var item = exchange.SingleEvent(AuditEventType.Activity);
        Assert.False(item.Tags.HasFlag(AuditTag.PiiMasked));
        exchange.AssertAttribution(item, InvoiceSource);
    }

    [Theory]
    [InlineData("unapproved", true)]
    [InlineData("unapproved", false)]
    [InlineData("malformed", true)]
    [InlineData("malformed", false)]
    [InlineData("duplicate", true)]
    [InlineData("duplicate", false)]
    [InlineData("nonfinite", true)]
    [InlineData("nonfinite", false)]
    [InlineData("overflow", true)]
    [InlineData("overflow", false)]
    [InlineData("at-limit", true)]
    [InlineData("at-limit", false)]
    [InlineData("empty", true)]
    [InlineData("empty", false)]
    [InlineData("zero-limit", true)]
    [InlineData("zero-limit", false)]
    public async Task EachDirectionEnforcesItsOwnTypeParsingAndByteBoundary(string scenario, bool input)
    {
        (string body, int limit, int observed) = BoundaryCase(scenario);
        using var exchange = new AuditHttpExchange(
            input ? body : AuditHttpExchange.Input,
            input ? AuditHttpExchange.Output : body)
        {
            ResponseType = !input && scenario == "unapproved" ? "text/plain" : "application/json",
            Options = new AuditHttpOptions
            {
                MaxRequestBytes = input ? limit : FullLimit,
                MaxResponseBytes = input ? FullLimit : limit,
            },
        };
        if (input && scenario == "unapproved")
        {
            exchange.Context.Request.ContentType = "text/plain";
        }

        await exchange.RunAsync();
        var activity = exchange.Activity();
        Assert.Equal(input ? observed : exchange.InputLength, activity.RequestSize);
        Assert.Equal(input ? exchange.OutputLength : observed, activity.ResponseSize);
        AssertMasked(input ? activity.ResponsePreview : activity.RequestPreview, input ? OutputLabel : InputLabel);
        var preview = input ? activity.RequestPreview : activity.ResponsePreview;
        if (scenario == "at-limit")
        {
            var document = JsonSerializer.SerializeToElement(preview);
            Assert.Equal(JsonValueKind.Object, document.ValueKind);
            Assert.Empty(document.EnumerateObject());
        }
        else
        {
            AssertOmitted(preview);
        }

        exchange.AssertNoBodyDisclosure();
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, false)]
    public async Task MaskingFailureDropsOnlyTheAffectedPreviewAndWarningsContainNoPrivateData(
        bool rejectInput, bool rejectOutput, bool withLogger)
    {
        using var exchange = new AuditHttpExchange
        {
            Masker = new SelectiveMasker(rejectInput, rejectOutput),
            WithLogger = withLogger,
        };
        await exchange.RunAsync();
        var activity = exchange.Activity();
        Assert.Equal(exchange.InputLength, activity.RequestSize);
        Assert.Equal(exchange.OutputLength, activity.ResponseSize);
        AssertMaskResult(activity.RequestPreview, rejectInput, InputLabel);
        AssertMaskResult(activity.ResponsePreview, rejectOutput, OutputLabel);
        var item = exchange.SingleEvent(AuditEventType.Activity);
        Assert.Equal(!rejectInput || !rejectOutput, item.Tags.HasFlag(AuditTag.PiiMasked));
        exchange.AssertNoBodyDisclosure();
        exchange.AssertSafeLogs();
        if (withLogger)
        {
            int failures = rejectInput && rejectOutput ? 2 : 1;
            Assert.Equal(failures, exchange.Log.At(LogLevel.Warning).Count());
        }
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public async Task CancellationByTheMaskerPropagatesAtTheAffectedBoundary(bool input, int expectedCalls)
    {
        using var exchange = new AuditHttpExchange { Masker = new SelectiveMasker(input, !input, cancel: true) };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exchange.RunAsync());
        Assert.Equal(expectedCalls, exchange.Calls);
        Assert.Same(exchange.Destination, exchange.Context.Response.Body);
        exchange.AssertNoBodyDisclosure();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResponseCaptureForwardsMixedWritesImmediatelyAndRestoresTheOpenDestination(bool fail)
    {
        using var exchange = new AuditHttpExchange();
        var failure = new InvalidOperationException(AuditHttpExchange.DelegateFailure);
        var error = await Record.ExceptionAsync(() => exchange.RunAsync(async http =>
        {
            var body = http.Response.Body;
            AssertWriteOnly(body);
            WriteSynchronousPrefix(body, exchange.Destination);
            const string last = "\"password\":\"synthetic-out-private\"}}";
            await body.WriteAsync(Encoding.UTF8.GetBytes(last), http.RequestAborted);
            AssertBytes(exchange.Destination, AuditHttpExchange.Output);
            if (fail)
            {
                throw failure;
            }
        }));

        if (fail)
        {
            Assert.True(ReferenceEquals(failure, error), "The original delegate failure must reach the caller.");
        }
        else
        {
            Assert.True(error is null, "Response capture failed during ordinary writes.");
            var activity = exchange.Activity();
            Assert.Equal(exchange.OutputLength, activity.ResponseSize);
            AssertMasked(activity.ResponsePreview, OutputLabel);
        }

        exchange.AssertDelivered();
        Assert.True(exchange.Context.Response.Body.CanWrite);
        exchange.Context.Response.Body.WriteByte(32);
        AssertBytes(exchange.Destination, AuditHttpExchange.Output + " ");
    }

    [Fact]
    public async Task ErrorAtTheMinimumPublishesOnlyTheApiExceptionWithItsOriginalAttribution()
    {
        using var exchange = ErrorThreshold();
        var failure = new InvalidOperationException(AuditHttpExchange.DelegateFailure);
        await AssertOriginalAsync(exchange, failure);
        var item = exchange.SingleEvent(AuditEventType.Exception);
        Assert.Equal(AuditSeverity.Error, item.Severity);
        exchange.AssertAttribution(item, InvoiceSource);
        var payload = Assert.IsType<ExceptionEventPayload>(item.Payload);
        Assert.Equal(ExceptionArea.Api, payload.Area);
        Assert.Equal(AuditHttpExchange.Path, payload.RouteOrLocation);
    }

    [Fact]
    public async Task WarningBelowTheErrorMinimumPropagatesWithoutAPublicationAttempt()
    {
        using var exchange = ErrorThreshold();
        await AssertOriginalAsync(exchange, new UnauthorizedAccessException(AuditHttpExchange.DelegateFailure));
        exchange.AssertNoPublication();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnExceptionPublicationFailureCannotReplaceTheDelegateErrorOrDiscloseItsDetails(bool withLogger)
    {
        using var exchange = ErrorThreshold(failPublication: true, withLogger: withLogger);
        await AssertOriginalAsync(exchange, new InvalidOperationException(AuditHttpExchange.DelegateFailure));
        exchange.SingleEvent(AuditEventType.Exception);
        if (withLogger)
        {
            Assert.NotEmpty(exchange.Log.At(LogLevel.Warning));
            exchange.AssertSafeLogs();
        }
    }

    [Fact]
    public async Task RequestCancellationAfterSuccessfulDispatchPreventsCompletion()
    {
        using var exchange = new AuditHttpExchange();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => exchange.RunAsync(_ =>
        {
            exchange.Cancel();
            return Task.CompletedTask;
        }));
        Assert.Equal(1, exchange.Calls);
        exchange.AssertNoCompletion();
        Assert.Same(exchange.Destination, exchange.Context.Response.Body);
    }

    private static AuditHttpExchange ErrorThreshold(bool failPublication = false, bool withLogger = true) => new()
    {
        Options = new AuditHttpOptions { MinExceptionSeverity = AuditSeverity.Error },
        FailPublication = failPublication,
        WithLogger = withLogger,
    };

    private static async Task AssertOriginalAsync(AuditHttpExchange exchange, Exception expected)
    {
        var error = await Record.ExceptionAsync(() => exchange.RunAsync(async http =>
        {
            await http.Response.Body.WriteAsync(Encoding.UTF8.GetBytes(AuditHttpExchange.Output), http.RequestAborted);
            throw expected;
        }));
        Assert.True(ReferenceEquals(expected, error), "The caller did not receive the original downstream exception.");
        Assert.Equal(1, exchange.Calls);
        Assert.Same(exchange.Destination, exchange.Context.Response.Body);
    }

    private static void WriteSynchronousPrefix(Stream body, AuditHttpExchange.FlushDestination destination)
    {
        const string first = "{\"label\":\"out-λ\",";
        const string second = "\"nested\":{";
        var padded = Encoding.UTF8.GetBytes("xx" + first + "yy");
        body.Write(padded, 2, padded.Length - 4);
        AssertBytes(destination, first);
        body.Write(Encoding.UTF8.GetBytes(second).AsSpan());
        AssertBytes(destination, first + second);
        body.Flush();
        Assert.True(destination.Flushed);
    }

    private static void AssertWriteOnly(Stream stream)
    {
        Assert.True(stream.CanWrite);
        Assert.False(stream.CanRead);
        Assert.False(stream.CanSeek);
        Assert.Throws<NotSupportedException>(() => { _ = stream.Length; });
        Assert.Throws<NotSupportedException>(() => { _ = stream.Position; });
        Assert.Throws<NotSupportedException>(() => stream.Position = 1);
        Assert.Throws<NotSupportedException>(() => stream.Read(new byte[3], 1, 1));
        Assert.Throws<NotSupportedException>(() => stream.Seek(1, SeekOrigin.Begin));
        Assert.Throws<NotSupportedException>(() => stream.SetLength(1));
    }

    private static void AssertBytes(MemoryStream destination, string expected) =>
        Assert.True(Encoding.UTF8.GetBytes(expected).AsSpan().SequenceEqual(destination.ToArray()), "Unexpected forwarded bytes.");

    private static void SetMetadata(AuditHttpExchange exchange, object metadata) =>
        exchange.Context.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(metadata), "other-display-name"));

    private static (string Body, int Limit, int Observed) BoundaryCase(string scenario)
    {
        const string malformed = """{"label":"π","broken":""";
        const string duplicate = """{"same":"a","same":"b"}""";
        const string nonfinite = """{"amount":1e9999}""";
        return scenario switch
        {
            "unapproved" => ("{}", FullLimit, 0),
            "malformed" => (malformed, FullLimit, Encoding.UTF8.GetByteCount(malformed)),
            "duplicate" => (duplicate, FullLimit, Encoding.UTF8.GetByteCount(duplicate)),
            "nonfinite" => (nonfinite, FullLimit, Encoding.UTF8.GetByteCount(nonfinite)),
            "overflow" => ("{} x", 2, 3),
            "at-limit" => ("{}", 2, 2),
            "empty" => (string.Empty, FullLimit, 0),
            "zero-limit" => ("{}", 0, 0),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
    }

    private static void AssertMaskResult(object? preview, bool rejected, string label)
    {
        if (rejected)
        {
            AssertOmitted(preview);
        }
        else
        {
            AssertMasked(preview, label);
        }
    }

    private static void AssertOmitted(object? preview)
    {
        bool omitted = preview is null;
        Assert.True(omitted, "An ineligible body contributed a preview.");
    }

    private static void AssertMasked(object? preview, string label)
    {
        var value = JsonSerializer.SerializeToElement(preview);
        bool matches = value.ValueKind == JsonValueKind.Object &&
            value.TryGetProperty("label", out var sibling) && sibling.ValueEquals(label) &&
            value.TryGetProperty("nested", out var nested) && nested.ValueKind == JsonValueKind.Object &&
            nested.TryGetProperty("password", out var password) && password.ValueEquals("****");
        Assert.True(matches, "A safe sibling or the nested redaction is missing.");
        Assert.False(AuditHttpExchange.ContainsBodyMarker(value.GetRawText()), "An original private field survived masking.");
    }

    private sealed class SelectiveMasker(bool rejectInput, bool rejectOutput, bool cancel = false) : IAuditMaskingService
    {
        private readonly JsonMaskingService inner = new();
        internal bool ReceivedPayload { get; private set; }

        public MaskingResult ApplyMasking(object payload)
        {
            ReceivedPayload = true;
            bool input = JsonSerializer.SerializeToElement(payload).GetProperty("label").ValueEquals(InputLabel);
            if (input ? rejectInput : rejectOutput)
            {
                if (cancel)
                {
                    throw new OperationCanceledException(new CancellationToken(canceled: true));
                }

                throw new InvalidDataException(AuditHttpExchange.MaskFailure);
            }

            return inner.ApplyMasking(payload);
        }
    }
}
