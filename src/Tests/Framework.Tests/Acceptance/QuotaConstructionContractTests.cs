using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Auditing;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TenantAccessor = Finbuckle.MultiTenant.Abstractions.IMultiTenantContextAccessor<GhaylStack.Framework.Shared.Multitenancy.AppTenantInfo>;

namespace Framework.Tests.Quota;

public sealed class QuotaConstructionContractTests
{
    private static readonly DateTimeOffset Epoch = new(2042, 4, 8, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Public_constructor_requires_the_five_named_dependencies_in_order()
    {
        var middleware = typeof(QuotaEnforcementMiddleware);
        Assert.True(middleware.IsPublic);
        Assert.True(middleware.IsSealed);
        Assert.True(typeof(IMiddleware).IsAssignableFrom(middleware));
        var constructor = Assert.Single(middleware.GetConstructors());
        var nullability = new NullabilityInfoContext();
        Assert.Collection(constructor.GetParameters(),
            p => Required(p, "quotaService", typeof(IQuotaService)),
            p => Required(p, "tenantAccessor", typeof(TenantAccessor)),
            p => Required(p, "options", typeof(QuotaOptions)),
            p => Required(p, "logger", typeof(ILogger<QuotaEnforcementMiddleware>)),
            p => Required(p, "timeProvider", typeof(TimeProvider)));

        void Required(ParameterInfo parameter, string name, Type type)
        {
            Assert.Equal(name, parameter.Name);
            Assert.Equal(type, parameter.ParameterType);
            Assert.False(parameter.IsOptional);
            Assert.False(parameter.HasDefaultValue);
            Assert.Equal(NullabilityState.NotNull, nullability.Create(parameter).ReadState);
        }
    }

    public static TheoryData<int, string> MissingDependencies
    {
        get
        {
            var cases = new TheoryData<int, string>();
            // Each bit is a missing argument, starting with the service in bit zero.
            string[] names = ["quotaService", "tenantAccessor", "options", "logger", "timeProvider"];
            for (var mask = 1; mask < 1 << names.Length; mask++)
            {
                cases.Add(mask, names[System.Numerics.BitOperations.TrailingZeroCount((uint)mask)]);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(MissingDependencies))]
    public void First_missing_argument_wins_before_any_interaction(int mask, string parameter)
    {
        var inputs = new Inputs();
        Check();
        inputs.Options.Enabled = false;
        Check();
        inputs.Options.Enabled = true;
        inputs.Options.PeriodCounterRetentionDays = -7;
        Check();

        void Check()
        {
            var enabled = inputs.Options.Enabled;
            var retention = inputs.Options.PeriodCounterRetentionDays;
            Assert.Throws<ArgumentNullException>(parameter, () => new QuotaEnforcementMiddleware(
                (mask & 1) != 0 ? null! : inputs.Service,
                (mask & 2) != 0 ? null! : inputs.Accessor,
                (mask & 4) != 0 ? null! : inputs.Options,
                (mask & 8) != 0 ? null! : inputs.Logger,
                (mask & 16) != 0 ? null! : inputs.Clock));
            inputs.AssertUntouched(enabled, retention);
        }
    }

    [Theory]
    [InlineData(true, 90)]
    [InlineData(false, 90)]
    [InlineData(true, -1)]
    [InlineData(false, -1)]
    public void Construction_leaves_even_unconfigured_dependencies_and_invalid_options_alone(
        bool enabled, int retention)
    {
        var inputs = new Inputs();
        inputs.Options.Enabled = enabled;
        inputs.Options.PeriodCounterRetentionDays = retention;
        inputs.Options.KeyPrefix = "synthetic-prefix";
        inputs.Options.DefaultPlan = "synthetic-plan";
        var plans = inputs.Options.Plans;

        IMiddleware result = new QuotaEnforcementMiddleware(
            quotaService: inputs.Service, tenantAccessor: inputs.Accessor, options: inputs.Options,
            logger: inputs.Logger, timeProvider: inputs.Clock);

        Assert.NotNull(result);
        inputs.AssertUntouched(enabled, retention);
        Assert.Equal("synthetic-prefix", inputs.Options.KeyPrefix);
        Assert.Equal("synthetic-plan", inputs.Options.DefaultPlan);
        Assert.Same(plans, inputs.Options.Plans);
    }

    [Theory]
    [InlineData(true, "InMemoryQuotaService")]
    [InlineData(false, "NoopQuotaService")]
    public void Registration_activates_transient_middleware_with_scoped_service(bool enabled, string serviceName)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["QuotaOptions:Enabled"] = enabled.ToString() }).Build();
        var services = new ServiceCollection();
        var accessor = Substitute.For<TenantAccessor>();
        services.AddSingleton(accessor);
        Assert.Same(services, services.AddGhaylQuotas(configuration));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var a = first.ServiceProvider;
        var b = second.ServiceProvider;
        var instance = a.GetRequiredService<QuotaEnforcementMiddleware>();
        Assert.NotSame(instance, a.GetRequiredService<QuotaEnforcementMiddleware>());
        Assert.NotSame(instance, b.GetRequiredService<QuotaEnforcementMiddleware>());
        Assert.Empty(accessor.ReceivedCalls());
        var options = a.GetRequiredService<QuotaOptions>();
        Assert.Equal(enabled, options.Enabled);
        Assert.Same(options, b.GetRequiredService<QuotaOptions>());
        Assert.Same(a.GetRequiredService<TimeProvider>(), b.GetRequiredService<TimeProvider>());
        var service = a.GetRequiredService<IQuotaService>();
        Assert.Equal(serviceName, service.GetType().Name);
        Assert.Same(service, a.GetRequiredService<IQuotaService>());
        Assert.NotSame(service, b.GetRequiredService<IQuotaService>());
    }

    [Fact]
    public async Task Registered_pipeline_uses_the_host_clock_and_current_request_scope()
    {
        var inputs = new Inputs();
        inputs.Tenant("synthetic-pipeline");
        inputs.Clock.GetUtcNow().Returns(Epoch);
        inputs.Refuse(Epoch.AddSeconds(17));
        var services = new ServiceCollection();
        services.AddSingleton(inputs.Accessor);
        services.AddSingleton(inputs.Clock);
        services.AddScoped<IMiddlewareFactory, MiddlewareFactory>();
        services.AddGhaylQuotas(new ConfigurationBuilder().Build());
        services.AddScoped<IQuotaService>(_ => inputs.Service);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        Assert.Same(inputs.Clock, scope.ServiceProvider.GetRequiredService<TimeProvider>());
        using var request = new Request();
        request.Context.RequestServices = scope.ServiceProvider;
        var app = new ApplicationBuilder(provider);
        Assert.Same(app, app.UseGhaylQuotas());
        app.Run(request.Next);

        await app.Build()(request.Context);

        inputs.AssertCharge("synthetic-pipeline", request);
        Assert.Equal(0, request.NextCalls);
        Assert.Equal(StatusCodes.Status429TooManyRequests, request.Context.Response.StatusCode);
        Assert.Equal("17", Assert.Single(request.Context.Response.Headers.RetryAfter));
    }

    [Theory]
    [InlineData(true, true, "context")]
    [InlineData(true, false, "context")]
    [InlineData(false, true, "next")]
    public async Task Request_guards_precede_resolution_even_when_disabled(
        bool missingContext, bool missingNext, string parameter)
    {
        var inputs = new Inputs();
        inputs.Options.Enabled = false;
        var middleware = inputs.Create();
        using var request = new Request();

        await Assert.ThrowsAsync<ArgumentNullException>(parameter, () => middleware.InvokeAsync(
            missingContext ? null! : request.Context, missingNext ? null! : request.Next));

        inputs.AssertUntouched(false, 90);
        Assert.Equal(0, request.NextCalls);
    }

    [Fact]
    public async Task Same_instance_observes_live_options_tenants_and_cancellation_tokens()
    {
        var inputs = new Inputs();
        inputs.Options.Enabled = false;
        inputs.Admit();
        var middleware = inputs.Create();
        inputs.AssertUntouched(false, 90);
        using var disabled = new Request();
        await disabled.InvokeAllowed(middleware);
        inputs.AssertUntouched(false, 90);

        inputs.Options.Enabled = true;
        foreach (var id in new[] { "synthetic-one", "synthetic-two" })
        {
            inputs.Tenant(id);
            using var request = new Request();
            await request.InvokeAllowed(middleware);
            inputs.AssertCharge(id, request);
            inputs.Service.Calls.Clear();
        }

        inputs.Options.Enabled = false;
        inputs.Accessor.ClearReceivedCalls();
        using var disabledAgain = new Request();
        await disabledAgain.InvokeAllowed(middleware);
        Assert.Empty(inputs.Accessor.ReceivedCalls());
        inputs.AssertNoCharge();
        Assert.Empty(inputs.Clock.ReceivedCalls());
    }

    [Fact]
    public async Task Next_waits_for_a_single_successful_admission()
    {
        var inputs = new Inputs();
        inputs.Tenant("synthetic-pending");
        var decision = new TaskCompletionSource<QuotaCheckResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        inputs.Respond(() => new ValueTask<QuotaCheckResult>(decision.Task));
        var middleware = inputs.Create();
        using var request = new Request();

        var pending = middleware.InvokeAsync(request.Context, request.Next);
        Assert.False(pending.IsCompleted);
        Assert.Equal(0, request.NextCalls);
        decision.SetResult(new QuotaCheckResult(true, QuotaResource.ApiCalls, 1, 10, null));
        await pending.WaitAsync(TestContext.Current.CancellationToken);

        inputs.AssertCharge("synthetic-pending", request);
        Assert.Equal(1, request.NextCalls);
        Assert.False(request.Context.Items.ContainsKey(HttpContextItemKeys.QuotaRejected));
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/healthz")]
    [InlineData("/ready")]
    [InlineData("/live")]
    [InlineData("/alive")]
    [InlineData("/metrics")]
    public async Task Operational_roots_bypass_only_on_a_segment_boundary(string root)
    {
        var inputs = new Inputs();
        inputs.Tenant("synthetic-segment");
        inputs.Admit();
        var middleware = inputs.Create();
        using var exact = new Request(root);
        using var child = new Request(root.ToUpperInvariant() + "/details");
        await exact.InvokeAllowed(middleware);
        await child.InvokeAllowed(middleware);
        Assert.Empty(inputs.Accessor.ReceivedCalls());
        inputs.AssertNoCharge();

        using var prefix = new Request(root + "check");
        await prefix.InvokeAllowed(middleware);
        inputs.AssertCharge("synthetic-segment", prefix);
    }

    [Theory]
    [InlineData("no-context")]
    [InlineData("no-record")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \t ")]
    public async Task Missing_tenant_cannot_be_supplied_by_the_client(string? id)
    {
        var inputs = new Inputs();
        switch (id)
        {
            case "no-context":
                inputs.Accessor.MultiTenantContext.Returns(_ => null!);
                break;
            case "no-record":
                inputs.Accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(null));
                break;
            default:
                inputs.Tenant(id!);
                break;
        }

        using var request = new Request();
        await request.InvokeAllowed(inputs.Create());
        Assert.NotEmpty(inputs.Accessor.ReceivedCalls());
        inputs.AssertNoCharge();
        Assert.Empty(inputs.Clock.ReceivedCalls());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Admission_fault_or_cancellation_is_propagated_without_false_rejection(bool cancel)
    {
        var inputs = new Inputs();
        inputs.Tenant("synthetic-fault");
        using var request = new Request();
        var failure = new InvalidOperationException("Synthetic fault");
        var middleware = inputs.Create();
        if (cancel)
        {
            request.Abort();
        }

        inputs.Respond(() => cancel
            ? ValueTask.FromCanceled<QuotaCheckResult>(request.Context.RequestAborted)
            : ValueTask.FromException<QuotaCheckResult>(failure));
        Task Invoke() => middleware.InvokeAsync(request.Context, request.Next);
        if (cancel)
        {
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(Invoke);
            Assert.Equal(request.Context.RequestAborted, error.CancellationToken);
        }
        else
        {
            Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(Invoke));
        }

        inputs.AssertCharge("synthetic-fault", request);
        Assert.Equal(0, request.NextCalls);
        Assert.Equal(StatusCodes.Status200OK, request.Context.Response.StatusCode);
        Assert.False(request.Context.Items.ContainsKey(HttpContextItemKeys.QuotaRejected));
        Assert.Equal(0, request.Body.Length);
        Assert.Empty(inputs.Clock.ReceivedCalls());
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(-1L, null)]
    [InlineData(0L, null)]
    [InlineData(1L, "1")]
    [InlineData(TimeSpan.TicksPerSecond, "1")]
    [InlineData(TimeSpan.TicksPerSecond + 1, "2")]
    [InlineData(2_147_483_648L * TimeSpan.TicksPerSecond, "2147483648")]
    public async Task Rejection_replaces_stale_retry_header_using_the_live_clock(
        long? ticksUntilReset, string? retryAfter)
    {
        var now = Epoch;
        var inputs = new Inputs();
        inputs.Clock.GetUtcNow().Returns(_ => now);
        inputs.Logger.IsEnabled(LogLevel.Warning).Returns(true);
        var middleware = inputs.Create();
        inputs.AssertUntouched(true, 90);
        now = now.AddHours(3);
        DateTimeOffset? reset = ticksUntilReset.HasValue ? now.AddTicks(ticksUntilReset.Value) : null;
        inputs.Tenant("synthetic-rejected");
        inputs.Refuse(reset);
        using var request = new Request();
        request.Context.Response.Headers.RetryAfter = "999";

        await middleware.InvokeAsync(request.Context, request.Next);

        inputs.AssertCharge("synthetic-rejected", request);
        Assert.Equal(0, request.NextCalls);
        var response = request.Context.Response;
        Assert.Equal(StatusCodes.Status429TooManyRequests, response.StatusCode);
        Assert.True(Assert.IsType<bool>(request.Context.Items[HttpContextItemKeys.QuotaRejected]));
        Assert.StartsWith("application/problem+json", response.ContentType, StringComparison.OrdinalIgnoreCase);
        if (retryAfter is null)
        {
            Assert.False(response.Headers.ContainsKey("Retry-After"));
        }
        else
        {
            Assert.Equal(retryAfter, Assert.Single(response.Headers.RetryAfter));
        }

        if (reset is null)
        {
            Assert.Empty(inputs.Clock.ReceivedCalls());
        }
        else
        {
            inputs.Clock.Received().GetUtcNow();
        }

        using var document = JsonDocument.Parse(request.Body.ToArray());
        var problem = document.RootElement;
        Assert.Equal(429, problem.GetProperty("status").GetInt32());
        Assert.Equal(request.Context.Request.Path.Value, problem.GetProperty("instance").GetString());
        Assert.Equal(request.Context.TraceIdentifier, problem.GetProperty("traceId").GetString());
        Assert.Equal("synthetic-correlation", problem.GetProperty("correlationId").GetString());
        Assert.Equal("ApiCalls", problem.GetProperty("resource").GetString());
        Assert.Equal(12L, problem.GetProperty("currentUsage").GetInt64());
        Assert.Equal(10L, problem.GetProperty("limit").GetInt64());
        if (reset.HasValue)
        {
            Assert.Equal(reset.Value.ToString("O", CultureInfo.InvariantCulture),
                problem.GetProperty("resetAtUtc").GetString());
        }
        else
        {
            Assert.False(problem.TryGetProperty("resetAtUtc", out var value) && value.ValueKind != JsonValueKind.Null);
        }

        inputs.AssertWarning();
    }

    [Fact]
    public async Task Two_instances_remain_bound_to_their_own_service_accessor_logger_and_clock()
    {
        var a = new Inputs();
        var b = new Inputs();
        var first = a.Create();
        var second = b.Create();
        a.Tenant("synthetic-A");
        b.Tenant("synthetic-B");
        a.Refuse(Epoch.AddSeconds(10));
        b.Refuse(Epoch.AddSeconds(10));
        a.Clock.GetUtcNow().Returns(Epoch);
        b.Clock.GetUtcNow().Returns(Epoch.AddSeconds(6));
        a.Logger.IsEnabled(LogLevel.Warning).Returns(true);
        b.Logger.IsEnabled(LogLevel.Warning).Returns(false);
        using var one = new Request();
        using var two = new Request();

        await first.InvokeAsync(one.Context, one.Next);
        b.AssertUntouched(true, 90);
        await second.InvokeAsync(two.Context, two.Next);

        a.AssertCharge("synthetic-A", one);
        b.AssertCharge("synthetic-B", two);
        Assert.Equal("10", Assert.Single(one.Context.Response.Headers.RetryAfter));
        Assert.Equal("4", Assert.Single(two.Context.Response.Headers.RetryAfter));
        Assert.Equal(0, one.NextCalls);
        Assert.Equal(0, two.NextCalls);
        a.AssertWarning();
        Assert.DoesNotContain(b.Logger.ReceivedCalls(), call => call.GetMethodInfo().Name == nameof(ILogger.Log));
    }

    private sealed class Request : IDisposable
    {
        private readonly CancellationTokenSource _abort =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        internal Request(string path = "/api/synthetic")
        {
            Context.Request.Path = path;
            Context.Request.Headers["X-Tenant-Id"] = "client-header";
            Context.Request.QueryString = new QueryString("?tenantId=client-query");
            Context.RequestAborted = _abort.Token;
            Context.TraceIdentifier = "synthetic-trace";
            Context.Request.Headers["X-Correlation-Id"] = "synthetic-correlation";
            Context.Response.Body = Body;
        }

        internal DefaultHttpContext Context { get; } = new();
        internal MemoryStream Body { get; } = new();
        internal int NextCalls { get; private set; }

        internal void Abort() => _abort.Cancel();

        internal Task Next(HttpContext context)
        {
            Assert.Same(Context, context);
            NextCalls++;
            return Task.CompletedTask;
        }

        internal async Task InvokeAllowed(QuotaEnforcementMiddleware middleware)
        {
            await middleware.InvokeAsync(Context, Next);
            Assert.Equal(1, NextCalls);
            Assert.False(Context.Items.ContainsKey(HttpContextItemKeys.QuotaRejected));
            Assert.Equal(StatusCodes.Status200OK, Context.Response.StatusCode);
        }

        public void Dispose()
        {
            _abort.Dispose();
            Body.Dispose();
        }
    }

    private sealed class AdmissionProbe : IQuotaService
    {
        internal List<(string Tenant, QuotaResource Resource, long Amount, CancellationToken Token)> Calls { get; } = [];
        internal int OtherCalls { get; private set; }
        internal Func<ValueTask<QuotaCheckResult>> Respond { get; set; } =
            () => throw new InvalidOperationException("Unexpected admission");

        public ValueTask<QuotaCheckResult> CheckAndRecordAsync(
            string tenantId, QuotaResource resource, long amount, CancellationToken ct = default)
        {
            Calls.Add((tenantId, resource, amount, ct));
            return Respond();
        }

        public ValueTask<QuotaCheckResult> CheckAsync(
            string tenantId, QuotaResource resource, long amount, CancellationToken ct = default) => throw Unexpected();

        public ValueTask<long> RecordAsync(
            string tenantId, QuotaResource resource, long amount, CancellationToken ct = default) => throw Unexpected();

        public ValueTask<long> GetCurrentAsync(
            string tenantId, QuotaResource resource, CancellationToken ct = default) => throw Unexpected();

        public ValueTask<long> GetForPeriodAsync(
            string tenantId, QuotaResource resource, int year, int month, CancellationToken ct = default) =>
            throw Unexpected();

        private InvalidOperationException Unexpected()
        {
            OtherCalls++;
            return new InvalidOperationException("Only atomic admission is permitted");
        }
    }

    private sealed class Inputs
    {
        internal AdmissionProbe Service { get; } = new();
        internal TenantAccessor Accessor { get; } = Substitute.For<TenantAccessor>();
        internal QuotaOptions Options { get; } = new();
        internal ILogger<QuotaEnforcementMiddleware> Logger { get; } = Substitute.For<ILogger<QuotaEnforcementMiddleware>>();
        internal TimeProvider Clock { get; } = Substitute.For<TimeProvider>();

        internal QuotaEnforcementMiddleware Create() => new(Service, Accessor, Options, Logger, Clock);

        internal void Tenant(string id) =>
            Accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(
                new AppTenantInfo(id, "unrelated-slug")));

        internal void Admit() => Respond(() => ValueTask.FromResult(
            new QuotaCheckResult(true, QuotaResource.ApiCalls, 2, 10, null)));

        internal void Refuse(DateTimeOffset? reset) => Respond(() => ValueTask.FromResult(
            new QuotaCheckResult(false, QuotaResource.ApiCalls, 12, 10, reset)));

        internal void Respond(Func<ValueTask<QuotaCheckResult>> respond) => Service.Respond = respond;

        internal void AssertWarning()
        {
            var log = Assert.Single(Logger.ReceivedCalls(), call => call.GetMethodInfo().Name == nameof(ILogger.Log));
            var args = log.GetArguments();
            Assert.Equal(LogLevel.Warning, Assert.IsType<LogLevel>(args[0]));
            var id = Assert.IsType<EventId>(args[1]);
            Assert.Equal(1502, id.Id);
            Assert.Equal("Rejected", id.Name);
            var fields = Assert.IsAssignableFrom<IEnumerable<KeyValuePair<string, object?>>>(args[2])
                .Where(pair => pair.Key != "{OriginalFormat}")
                .ToDictionary();
            Assert.Equal(["CurrentUsage", "Limit", "Resource"], fields.Keys.Order(StringComparer.Ordinal));
            Assert.Equal("ApiCalls", fields["Resource"]?.ToString());
            Assert.Equal(12L, fields["CurrentUsage"]);
            Assert.Equal(10L, fields["Limit"]);
        }

        internal void AssertCharge(string tenant, Request request)
        {
            Assert.Equal(0, Service.OtherCalls);
            Assert.Equal((tenant, QuotaResource.ApiCalls, 1L, request.Context.RequestAborted),
                Assert.Single(Service.Calls));
        }

        internal void AssertNoCharge()
        {
            Assert.Empty(Service.Calls);
            Assert.Equal(0, Service.OtherCalls);
        }

        internal void AssertUntouched(bool enabled, int retention)
        {
            Assert.Equal(enabled, Options.Enabled);
            Assert.Equal(retention, Options.PeriodCounterRetentionDays);
            AssertNoCharge();
            Assert.Empty(Accessor.ReceivedCalls());
            Assert.Empty(Logger.ReceivedCalls());
            Assert.Empty(Clock.ReceivedCalls());
        }
    }
}
