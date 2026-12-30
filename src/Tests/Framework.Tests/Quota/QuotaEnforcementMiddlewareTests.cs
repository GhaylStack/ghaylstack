using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Auditing;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;

namespace Framework.Tests.Quota;

public sealed class QuotaEnforcementMiddlewareTests
{
    private const string TenantId = "north-id";
    private const QuotaResource Calls = QuotaResource.ApiCalls;
    private static readonly DateTimeOffset March = new(2028, 3, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly AdmissionProbe _quota = new();
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenants =
        Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
    private readonly ILogger<QuotaEnforcementMiddleware> _logger =
        Substitute.For<ILogger<QuotaEnforcementMiddleware>>();
    private readonly RequestDelegate _next = Substitute.For<RequestDelegate>();
    private readonly QuotaOptions _options = new();
    private readonly TestClock _clock = new();
    private readonly QuotaEnforcementMiddleware _middleware;

    public QuotaEnforcementMiddlewareTests()
    {
        _tenants.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(new(TenantId, "north-slug")));
        _logger.IsEnabled(LogLevel.Warning).Returns(true);
        _middleware = new(_quota, _tenants, _options, _logger, _clock);
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/HEALTHZ/dependencies")]
    [InlineData("/ready/")]
    [InlineData("/LiVe")]
    [InlineData("/alive/probe")]
    [InlineData("/metrics")]
    public async Task Operations_paths_bypass_tenant_resolution_and_billing(string path)
    {
        await AssertUnmeteredAsync(Request(path));
        _tenants.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task Disabled_enforcement_leaves_a_regular_request_unmetered()
    {
        _options.Enabled = false;

        await AssertUnmeteredAsync(Request());
        _tenants.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task Missing_context_does_not_bill_a_tenant_named_in_the_request()
    {
        _tenants.MultiTenantContext.Returns((IMultiTenantContext<AppTenantInfo>)null!);

        await AssertUnmeteredAsync(Request());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public async Task Unresolved_or_blank_tenant_does_not_create_a_shared_counter(string? id)
    {
        AppTenantInfo? tenant = id is null ? null : new(id, "unresolved");
        _tenants.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(tenant));

        await AssertUnmeteredAsync(Request());
    }

    [Theory]
    [InlineData("/healthcare")]
    [InlineData("/healthz-old")]
    [InlineData("/ready2")]
    [InlineData("/livestream")]
    [InlineData("/aliveness")]
    [InlineData("/metrics.json")]
    [InlineData("/orders/health")]
    public async Task Similar_paths_require_one_atomic_charge_for_the_resolved_id(string path)
    {
        var http = Request(path);
        http.Response.Headers.RetryAfter = "8";
        using var request = new CancellationTokenSource();
        http.RequestAborted = request.Token;
        var pending = new TaskCompletionSource<QuotaCheckResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _quota.Decision = pending.Task;

        var invocation = _middleware.InvokeAsync(http, _next);
        _next.ReceivedCalls().ShouldBeEmpty();
        pending.SetResult(new(true, Calls, 10, 10, March));
        await invocation;

        _quota.Charges.ShouldHaveSingleItem().ShouldBe((TenantId, Calls, 1L, request.Token));
        await _next.Received(1).Invoke(http);
        http.Response.Headers.RetryAfter.ToString().ShouldBe("8");
        AssertNoRefusal(http);
    }

    [Fact]
    public async Task Counter_limits_and_rejections_are_isolated_between_tenants_and_utc_months()
    {
        var meter = new InMemoryQuotaService(new InMemoryQuotaStore(), _options,
            new QuotaPlanResolver(_options), [], _clock, _tenants);
        var middleware = new QuotaEnforcementMiddleware(meter, _tenants, _options, _logger, _clock);
        _clock.Now = March.AddTicks(-1);
        var north = new AppTenantInfo(TenantId, "north") { QuotaLimits = { [Calls] = 1 } };
        var south = new AppTenantInfo("south-id", "south") { QuotaLimits = { [Calls] = 2 } };

        async Task<DefaultHttpContext> SendAsync(AppTenantInfo tenant)
        {
            _tenants.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(tenant));
            var http = Request();
            await middleware.InvokeAsync(http, _next);
            return http;
        }

        var first = await SendAsync(north);
        var blocked = await SendAsync(north);
        var other = await SendAsync(south);
        await _next.Received(1).Invoke(first);
        await _next.DidNotReceive().Invoke(blocked);
        await _next.Received(1).Invoke(other);
        blocked.Response.StatusCode.ShouldBe(StatusCodes.Status429TooManyRequests);
        blocked.Response.Headers.RetryAfter.ToString().ShouldBe("1");
        blocked.Items[HttpContextItemKeys.QuotaRejected].ShouldBe(true);
        AssertNoRefusal(other);

        _clock.Now = March;
        var renewed = await SendAsync(north);
        await _next.Received(1).Invoke(renewed);
        AssertNoRefusal(renewed);
        var ct = TestContext.Current.CancellationToken;
        (await meter.GetForPeriodAsync(north.Id, Calls, 2028, 2, ct)).ShouldBe(1L);
        (await meter.GetForPeriodAsync(south.Id, Calls, 2028, 2, ct)).ShouldBe(1L);
        (await meter.GetCurrentAsync(north.Id, Calls, ct)).ShouldBe(1L);
        (await meter.GetCurrentAsync(south.Id, Calls, ct)).ShouldBe(0L);
    }

    [Fact]
    public async Task Refusal_returns_a_traceable_problem_and_logs_only_quota_fields()
    {
        using var activity = new Activity("quota-test");
        activity.SetIdFormat(ActivityIdFormat.W3C).Start();
        var http = Request();
        http.Request.Headers["X-Correlation-ID"] = new StringValues(["correlation-first", "correlation-second"]);
        http.Items["other"] = "preserved";
        const long usage = 9_007_199_254_740_993;
        const long limit = 9_007_199_254_740_992;
        _quota.Decision = Task.FromResult(new QuotaCheckResult(false, Calls, usage, limit, March));

        await _middleware.InvokeAsync(http, _next);

        _next.ReceivedCalls().ShouldBeEmpty();
        _quota.Charges.ShouldHaveSingleItem().ShouldBe((TenantId, Calls, 1L, http.RequestAborted));
        http.Items[HttpContextItemKeys.QuotaRejected].ShouldBe(true);
        http.Items["other"].ShouldBe("preserved");
        http.Response.StatusCode.ShouldBe(StatusCodes.Status429TooManyRequests);
        http.Response.ContentType.ShouldBe("application/problem+json");
        using var document = ReadProblem(http);
        var problem = document.RootElement;
        problem.GetProperty("status").GetInt32().ShouldBe(429);
        problem.GetProperty("title").GetString().ShouldBe("Quota Exceeded");
        problem.GetProperty("type").GetString().ShouldBe("https://datatracker.ietf.org/doc/html/rfc6585#section-4");
        problem.GetProperty("instance").GetString().ShouldBe("/v1/orders");
        problem.GetProperty("detail").GetString().ShouldBe(
            "Monthly quota for ApiCalls exceeded (9007199254740993/9007199254740992).");
        problem.GetProperty("resource").GetString().ShouldBe("ApiCalls");
        problem.GetProperty("currentUsage").GetInt64().ShouldBe(usage);
        problem.GetProperty("limit").GetInt64().ShouldBe(limit);
        problem.GetProperty("traceId").GetString().ShouldBe(activity.TraceId.ToString());
        problem.GetProperty("correlationId").GetString().ShouldBe("correlation-first");
        problem.GetRawText().ShouldNotContain("query-marker");
        problem.GetRawText().ShouldNotContain(TenantId);

        var log = _logger.ReceivedCalls().Single(call => call.GetMethodInfo().Name == nameof(ILogger.Log));
        var args = log.GetArguments();
        args[0].ShouldBe(LogLevel.Warning);
        args[1].ShouldBe(new EventId(1502, "Rejected"));
        var fields = args[2].ShouldBeAssignableTo<IEnumerable<KeyValuePair<string, object?>>>()
            .ShouldNotBeNull().ToDictionary();
        fields["Resource"].ShouldBe(Calls);
        fields["CurrentUsage"].ShouldBe(usage);
        fields["Limit"].ShouldBe(limit);
        fields.Count.ShouldBe(4); // Three values plus the structured log template.
        args[3].ShouldBeNull();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(-1L, null)]
    [InlineData(0L, null)]
    [InlineData(1L, "1")]
    [InlineData(TimeSpan.TicksPerSecond, "1")]
    [InlineData(TimeSpan.TicksPerSecond + 1, "2")]
    [InlineData(21_474_836_480_000_000L, "2147483648")]
    public async Task Retry_after_replaces_stale_hints_only_for_future_resets(long? ticks, string? seconds)
    {
        var http = Request();
        http.Response.Headers.RetryAfter = "stale";
        DateTimeOffset? reset = ticks.HasValue ? _clock.Now.AddTicks(ticks.Value) : null;
        _quota.Decision = Task.FromResult(new QuotaCheckResult(false, Calls, 0, 0, reset));
        var previous = Activity.Current;
        try
        {
            Activity.Current = null;
            await _middleware.InvokeAsync(http, _next);
        }
        finally
        {
            Activity.Current = previous;
        }

        _next.ReceivedCalls().ShouldBeEmpty();
        http.Response.StatusCode.ShouldBe(StatusCodes.Status429TooManyRequests);
        http.Response.Headers.ContainsKey("Retry-After").ShouldBe(seconds is not null);
        http.Response.Headers.RetryAfter.SingleOrDefault().ShouldBe(seconds);
        using var document = ReadProblem(http);
        var problem = document.RootElement;
        problem.GetProperty("traceId").GetString().ShouldBe(http.TraceIdentifier);
        problem.GetProperty("correlationId").GetString().ShouldBe(http.TraceIdentifier);
        problem.TryGetProperty("resetAtUtc", out var reported).ShouldBe(reset.HasValue);
        if (reset.HasValue)
        {
            reported.GetString().ShouldBe(reset.Value.ToString("O", CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public async Task Aborted_admission_propagates_cancellation_without_running_the_endpoint()
    {
        using var request = new CancellationTokenSource();
        var http = Request();
        http.RequestAborted = request.Token;
        var pending = new TaskCompletionSource<QuotaCheckResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _quota.Decision = pending.Task;

        var invocation = _middleware.InvokeAsync(http, _next);
        await request.CancelAsync();
        pending.SetCanceled(request.Token);

        var error = await Should.ThrowAsync<OperationCanceledException>(invocation);
        error.CancellationToken.ShouldBe(request.Token);
        _quota.Charges.ShouldHaveSingleItem().ShouldBe((TenantId, Calls, 1L, request.Token));
        _next.ReceivedCalls().ShouldBeEmpty();
        AssertNoRefusal(http);
    }

    [Fact]
    public async Task Uncertain_charge_propagates_the_failure_without_retry_or_false_refusal()
    {
        var http = Request();
        var timeout = new TimeoutException("Counter result unknown");
        _quota.Decision = Task.FromException<QuotaCheckResult>(timeout);

        var error = await Should.ThrowAsync<TimeoutException>(() => _middleware.InvokeAsync(http, _next));

        error.ShouldBeSameAs(timeout);
        _quota.Charges.ShouldHaveSingleItem();
        _next.ReceivedCalls().ShouldBeEmpty();
        AssertNoRefusal(http);
    }

    private async Task AssertUnmeteredAsync(DefaultHttpContext http)
    {
        await _middleware.InvokeAsync(http, _next);

        await _next.Received(1).Invoke(http);
        _quota.Charges.ShouldBeEmpty();
        AssertNoRefusal(http);
    }

    private static DefaultHttpContext Request(string path = "/v1/orders")
    {
        var http = new DefaultHttpContext { TraceIdentifier = "request-trace" };
        http.Request.Path = path;
        http.Request.Headers["X-Tenant-ID"] = "south-id";
        http.Request.QueryString = new QueryString("?tenant=south-id&marker=query-marker");
        http.Response.Body = new MemoryStream();
        return http;
    }

    private static void AssertNoRefusal(DefaultHttpContext http)
    {
        http.Items.ContainsKey(HttpContextItemKeys.QuotaRejected).ShouldBeFalse();
        http.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        http.Response.Body.Length.ShouldBe(0);
    }

    private static JsonDocument ReadProblem(DefaultHttpContext http)
    {
        http.Response.Body.Position = 0;
        return JsonDocument.Parse(http.Response.Body);
    }

    // Requests must use one atomic admission, never a separate preview and adjustment.
    private sealed class AdmissionProbe : IQuotaService
    {
        public Task<QuotaCheckResult>? Decision { get; set; }
        public List<(string Id, QuotaResource Resource, long Amount, CancellationToken Token)> Charges { get; } = [];

        public ValueTask<QuotaCheckResult> CheckAndRecordAsync(
            string tenantId, QuotaResource resource, long amount, CancellationToken ct = default)
        {
            Charges.Add((tenantId, resource, amount, ct));
            return new(Decision ?? throw new InvalidOperationException("Unexpected quota charge."));
        }

        public ValueTask<QuotaCheckResult> CheckAsync(
            string tenantId, QuotaResource resource, long amount, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public ValueTask<long> RecordAsync(
            string tenantId, QuotaResource resource, long amount, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public ValueTask<long> GetCurrentAsync(
            string tenantId, QuotaResource resource, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public ValueTask<long> GetForPeriodAsync(
            string tenantId, QuotaResource resource, int year, int month, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = March.AddHours(-1);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
