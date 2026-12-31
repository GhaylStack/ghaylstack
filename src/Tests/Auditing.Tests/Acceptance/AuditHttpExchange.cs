using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text;
using System.Text.Json;

namespace GhaylStack.Modules.Auditing.Tests.Acceptance;

internal sealed class AuditHttpExchange : IAuditPublisher, IDisposable
{
    internal const string Input = """{"label":"in-π","nested":{"password":"synthetic-in-private"}}""";
    internal const string Output = """{"label":"out-λ","nested":{"password":"synthetic-out-private"}}""";
    internal const string Path = "/api/v1/Invoices/42";
    internal const string TraceIdentifier = "http-trace-525";
    internal const string MaskFailure = "synthetic-mask-detail";
    internal const string PublishFailure = "synthetic-publication-detail";
    internal const string DelegateFailure = "synthetic-delegate-detail";
    private const string Tenant = "http-tenant";
    private const string UserId = "http-user-id";
    private const string UserName = "http-user-name";
    private readonly CancellationTokenSource abort = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    private readonly byte[] requestBytes;
    private readonly byte[] responseBytes;
    private readonly MemoryStream source;
    private readonly List<IAuditEvent> events = [];
    private CancellationToken publishedWith;

    internal AuditHttpExchange(string request = Input, string response = Output)
    {
        requestBytes = Encoding.UTF8.GetBytes(request);
        responseBytes = Encoding.UTF8.GetBytes(response);
        source = new MemoryStream(requestBytes, writable: false);
        Context.RequestAborted = abort.Token;
        Context.TraceIdentifier = TraceIdentifier;
        Context.Request.Method = HttpMethods.Post;
        Context.Request.Path = Path;
        Context.Request.QueryString = new QueryString("?ignored=parameter");
        Context.Request.ContentType = "application/json; charset=utf-8";
        Context.Request.ContentLength = requestBytes.Length;
        Context.Request.Body = source;
        Context.Response.Body = Destination;
    }

    internal DefaultHttpContext Context { get; } = new();
    internal FlushDestination Destination { get; } = new();
    internal AuditTestLog<AuditHttpMiddleware> Log { get; } = new();
    internal AuditHttpOptions Options { get; init; } = new();
    internal IAuditMaskingService? Masker { get; init; } = new JsonMaskingService();
    internal bool WithLogger { get; init; } = true;
    internal bool FailPublication { get; init; }
    internal string? CorrelationId { get; init; } = "scope-correlation";
    internal string? RequestId { get; init; } = "scope-request";
    internal string ResponseType { get; init; } = "application/problem+json";
    internal int Status { get; init; } = StatusCodes.Status201Created;
    internal int Calls { get; private set; }
    internal int InputLength => requestBytes.Length;
    internal int OutputLength => responseBytes.Length;

    public IAuditScope CurrentScope => new DefaultAuditScope(
        Tenant, UserId, UserName, "trace-id", "span-id", CorrelationId, RequestId, null, AuditTag.None);

    public ValueTask PublishAsync(IAuditEvent auditEvent, CancellationToken ct = default)
    {
        events.Add(auditEvent);
        publishedWith = ct;
        return FailPublication
            ? ValueTask.FromException(new InvalidDataException(PublishFailure))
            : ValueTask.CompletedTask;
    }

    public void Dispose()
    {
        source.Dispose();
        Destination.Dispose();
        abort.Dispose();
    }

    internal void Cancel() => abort.Cancel();

    internal async Task RunAsync(RequestDelegate? downstream = null)
    {
        var registry = new ServiceCollection();
        if (Masker is not null)
        {
            registry.AddSingleton(Masker);
        }

        if (WithLogger)
        {
            registry.AddSingleton<ILogger<AuditHttpMiddleware>>(Log);
        }

        using var services = registry.BuildServiceProvider();
        Context.RequestServices = services;
        var publisher = Audit.Publisher;
        var serializer = Audit.Serializer;
        try
        {
            Audit.Configure(this, new SystemTextJsonAuditSerializer());
            var middleware = new AuditHttpMiddleware(HandleAsync, Options, this);
            await middleware.InvokeAsync(Context);
        }
        finally
        {
            Audit.Configure(publisher, serializer);
        }

        async Task HandleAsync(HttpContext http)
        {
            Calls++;
            using var observed = new MemoryStream();
            await http.Request.Body.CopyToAsync(observed, http.RequestAborted);
            Assert.True(requestBytes.AsSpan().SequenceEqual(observed.ToArray()), "The delegate received a changed or partial request.");
            http.Response.StatusCode = Status;
            http.Response.ContentType = ResponseType;
            if (downstream is null)
            {
                await http.Response.Body.WriteAsync(responseBytes, http.RequestAborted);
            }
            else
            {
                await downstream(http);
            }
        }
    }

    internal void AssertDelivered()
    {
        Assert.Equal(1, Calls);
        Assert.Same(Destination, Context.Response.Body);
        Assert.True(responseBytes.AsSpan().SequenceEqual(Destination.ToArray()), "The client received a changed or partial response.");
    }

    internal void AssertNoPublication() => Assert.Empty(events.Select(item => item.EventType));

    internal void AssertNoCompletion() => Assert.DoesNotContain(AuditEventType.Activity, events.Select(item => item.EventType));

    internal void AssertNoBodyDisclosure()
    {
        foreach (var item in events)
        {
            var snapshot = JsonSerializer.Serialize(item.Payload);
            Assert.False(ContainsBodyMarker(snapshot), "A protected field reached the event boundary.");
        }
    }

    internal void AssertSafeLogs() =>
        Log.AssertSafe("synthetic-in-private", "synthetic-out-private", "in-π", "out-λ", MaskFailure, PublishFailure, DelegateFailure);

    internal IAuditEvent SingleEvent(AuditEventType family)
    {
        Assert.Equal(family, Assert.Single(events.Select(item => item.EventType)));
        Assert.Equal(abort.Token, publishedWith);
        return events[0];
    }

    internal ActivityEventPayload Activity()
    {
        AssertDelivered();
        var item = SingleEvent(AuditEventType.Activity);
        var activity = Assert.IsType<ActivityEventPayload>(item.Payload);
        Assert.Equal(ActivityKind.Http, activity.Kind);
        Assert.Equal(Context.Request.Path.Value, activity.Name);
        Assert.Equal(Status, activity.StatusCode);
        Assert.True(activity.DurationMs >= 0);
        return activity;
    }

    internal void AssertAttribution(IAuditEvent item, string sourceName)
    {
        Assert.Equal(Tenant, item.TenantId);
        Assert.Equal(UserId, item.UserId);
        Assert.Equal(UserName, item.UserName);
        Assert.Equal(CorrelationId ?? TraceIdentifier, item.CorrelationId);
        Assert.Equal(RequestId ?? TraceIdentifier, item.RequestId);
        Assert.Equal(sourceName, item.Source);
    }

    internal static bool ContainsBodyMarker(string text) =>
        text.Contains("synthetic-in-private", StringComparison.Ordinal) ||
        text.Contains("synthetic-out-private", StringComparison.Ordinal);

    internal sealed class FlushDestination : MemoryStream
    {
        internal bool Flushed { get; private set; }
        public override void Flush()
        {
            Flushed = true;
            base.Flush();
        }
    }
}
