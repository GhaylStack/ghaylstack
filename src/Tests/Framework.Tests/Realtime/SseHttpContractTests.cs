using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Web.Sse;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Tests.Realtime;

public sealed class SseHttpContractTests : IAsyncDisposable
{
    private readonly ICurrentUser _actor = Substitute.For<ICurrentUser>();
    private readonly Guid _subject = Guid.NewGuid();
    private readonly HeartbeatClock _clock = new();
    private readonly WebApplication _app;
    private readonly RequestDelegate _dispatch;
    private readonly SseConnectionManager _streams;

    public SseHttpContractTests()
    {
        _actor.IsAuthenticated().Returns(true);
        _actor.GetUserId().Returns(_subject);
        _actor.GetTenant().Returns("acme");

        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        builder.Services.AddAuthentication();
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton(_actor).AddSingleton<TimeProvider>(_clock)
            .AddDistributedMemoryCache().AddGhaylSse();
        _app = builder.Build();
        _streams = _app.Services.GetRequiredService<SseConnectionManager>();
        _dispatch = new ApplicationBuilder(_app.Services)
            .UseRouting().UseAuthorization()
            .UseEndpoints(routes => routes.MapGhaylSseEndpoints())
            .Build();
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();

    [Theory]
    [InlineData(false, true, "acme")]
    [InlineData(true, false, "acme")]
    [InlineData(true, true, null)]
    [InlineData(true, true, " ")]
    public async Task AuthorizingTheRouteIsInsufficientWithoutAScopedActor(
        bool signedIn, bool hasSubject, string? tenant)
    {
        _actor.IsAuthenticated().Returns(signedIn);
        _actor.GetUserId().Returns(hasSubject ? _subject : Guid.Empty);
        _actor.GetTenant().Returns(tenant);
        using var body = new MemoryStream();
        var result = await IssueAsync(body);
        Assert.Equal(StatusCodes.Status401Unauthorized, result.StatusCode);
        Assert.Equal(0, body.Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?token=")]
    [InlineData("?token=bad")]
    public async Task MissingOrMalformedTicketFailsQueryBinding(string query) =>
        await AssertDeniedAsync(query, expectedStatus: StatusCodes.Status400BadRequest);

    [Theory]
    [InlineData("?token=00000000-0000-0000-0000-000000000000")]
    [InlineData("?token=11111111-1111-1111-1111-111111111111")]
    public async Task WellFormedIdentifierWithoutALiveTicketIsUnauthorized(string query) =>
        await AssertDeniedAsync(query);

    [Fact]
    public async Task AnUnscopedTicketIsConsumedButNeverOpensAStream()
    {
        using var scope = _app.Services.CreateScope();
        var tickets = scope.ServiceProvider.GetRequiredService<ISseTokenService>();
        var ct = TestContext.Current.CancellationToken;
        var id = await tickets.IssueAsync(_subject.ToString("D"), null, ct);
        await AssertDeniedAsync($"?token={id:D}&tenant=acme");
        Assert.Null(await tickets.ConsumeAsync(id, ct));
    }

    [Fact]
    public async Task AnonymousStreamUsesOnlyTheIssuedScopeFramesDataAndCleansUpAfterCancellation()
    {
        using var ticketBody = new MemoryStream();
        var issued = await IssueAsync(ticketBody);
        Assert.Equal(StatusCodes.Status200OK, issued.StatusCode);
        using var json = JsonDocument.Parse(ticketBody.ToArray());
        var token = json.RootElement.GetProperty("token").GetGuid();
        Assert.NotEqual(Guid.Empty, token);

        using var disconnect = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        disconnect.CancelAfter(TimeSpan.FromSeconds(10));
        using var frames = new FlushedFrames();
        using var scope = _app.Services.CreateScope();
        var query = $"?token={token:D}&tenant=globex";
        var http = StreamRequest(scope, query, frames, disconnect.Token);
        var streaming = _dispatch(http);
        try
        {
            Assert.Equal(":connected\n\n", await frames.NextAsync(disconnect.Token));
            Assert.Equal(StatusCodes.Status200OK, http.Response.StatusCode);
            Assert.Equal("text/event-stream", http.Response.ContentType);
            Assert.Equal("no-cache", http.Response.Headers.CacheControl.ToString());
            Assert.Equal("keep-alive", http.Response.Headers.Connection.ToString());
            Assert.Equal("no", http.Response.Headers["X-Accel-Buffering"].ToString());
            Assert.Equal(1, _streams.ActiveConnections);
            await AssertDeniedAsync(query, expectedConnections: 1);

            string user = _subject.ToString("D");
            var change = new SseEvent("changed", "طلب\r\nevent: plain text\rend\n", "17");
            Assert.Equal(0, _streams.TrySend("globex", user, change));
            Assert.Equal(0, _streams.TrySend("acme", "other", change));
            Assert.Equal(1, _streams.TrySend("acme", user, change));
            Assert.Equal(1, _streams.Broadcast("acme", new("count", "2")));
            Assert.Equal("id: 17\nevent: changed\ndata: طلب\ndata: event: plain text\ndata: end\ndata: \n\n",
                await frames.NextAsync(disconnect.Token));
            Assert.Equal("event: count\ndata: 2\n\n", await frames.NextAsync(disconnect.Token));

            var pulse = await _clock.Ready.Task.WaitAsync(disconnect.Token);
            pulse();
            Assert.Equal(":heartbeat\n\n", await frames.NextAsync(disconnect.Token));
            Assert.Equal(1, _clock.Timers);
        }
        finally
        {
            await disconnect.CancelAsync();
            await streaming.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }

        Assert.Equal(0, _streams.ActiveConnections);
        Assert.Equal(0, _streams.Broadcast("acme", new("count", "3")));
    }

    private async Task<HttpResponse> IssueAsync(Stream body)
    {
        using var scope = _app.Services.CreateScope();
        var request = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,
            RequestAborted = TestContext.Current.CancellationToken,
            User = new ClaimsPrincipal(new ClaimsIdentity("test")),
        };
        request.Request.Method = HttpMethods.Post;
        request.Request.Path = "/api/v1/sse/token";
        request.Response.Body = body;
        await _dispatch(request);
        return request.Response;
    }

    private async Task AssertDeniedAsync(
        string query, int expectedConnections = 0, int expectedStatus = StatusCodes.Status401Unauthorized)
    {
        using var scope = _app.Services.CreateScope();
        using var body = new MemoryStream();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var http = StreamRequest(scope, query, body, timeout.Token);
        await _dispatch(http);
        Assert.Equal(expectedStatus, http.Response.StatusCode);
        Assert.Equal(0, body.Length);
        Assert.Equal(expectedConnections, _streams.ActiveConnections);
    }

    private static DefaultHttpContext StreamRequest(IServiceScope scope, string query, Stream body, CancellationToken ct)
    {
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider, RequestAborted = ct };
        http.Request.Method = HttpMethods.Get;
        http.Request.Path = "/api/v1/sse/stream";
        http.Request.QueryString = new QueryString(query);
        http.Request.Headers["tenant"] = "globex";
        http.Response.Body = body;
        return http;
    }

    // Record only data that crossed a flush boundary. A buffered writer must not look like a live stream.
    private sealed class FlushedFrames : MemoryStream
    {
        private readonly Channel<string> _frames = Channel.CreateUnbounded<string>();
        private int _offset;

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            var end = checked((int)Length);
            if (end > _offset)
            {
                _frames.Writer.TryWrite(Encoding.UTF8.GetString(GetBuffer(), _offset, end - _offset));
                _offset = end;
            }

            return base.FlushAsync(cancellationToken);
        }

        public ValueTask<string> NextAsync(CancellationToken ct) => _frames.Reader.ReadAsync(ct);
    }

    private sealed class HeartbeatClock : TimeProvider
    {
        internal TaskCompletionSource<Action> Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Timers { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert.Equal(TimeSpan.FromSeconds(15), dueTime);
            Assert.Equal(dueTime, period);
            Timers++;
            Ready.TrySetResult(() => callback(state));
            return Substitute.For<ITimer>();
        }
    }
}
