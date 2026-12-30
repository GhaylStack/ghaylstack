using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Jobs;
using GhaylStack.Framework.Shared.Multitenancy;
using Hangfire;
using Hangfire.Server;
using Microsoft.Extensions.DependencyInjection;

namespace Framework.Tests.Jobs;

public sealed class GhaylJobActivatorTests
{
    [Theory]
    [InlineData("\"acme\"")]
    [InlineData("""{"iD":"acme","Name":"untrusted","IsActive":false}""")]
    public void Job_receives_fresh_tenant_actor_and_perform_context_then_restores_caller(string stored)
    {
        using var worker = new Worker();
        var run = JobContexts.Performing(stored, "\"operator-7\"");

        using (var scope = worker.Activator.BeginScope(run))
        {
            var job = (Report)scope.Resolve(typeof(Report));
            job.Context.ShouldBeSameAs(run);
            job.Tenant.ShouldBeSameAs(worker.ActiveTenant);
            var actor = (ICurrentUserInitializer)scope.Resolve(typeof(ICurrentUserInitializer));
            actor.Received(1).SetCurrentUserId("operator-7");
            scope.Resolve(typeof(Trace)).ShouldBeSameAs(job.Trace);
        }

        worker.Releases.ShouldBe(["job", "scope"]);
        worker.Current.ShouldBeSameAs(worker.Caller);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    public void Unscoped_job_cannot_inherit_the_worker_tenant_or_previous_actor(string? absent)
    {
        using var worker = new Worker();
        using (var first = worker.Activator.BeginScope(JobContexts.Performing("\"acme\"", "\"operator-7\"")))
        {
            worker.Current.TenantInfo.ShouldBeSameAs(worker.ActiveTenant);
        }

        using (var second = worker.Activator.BeginScope(JobContexts.Performing(absent, absent)))
        {
            worker.Current.TenantInfo.ShouldBeNull();
            var actor = (ICurrentUserInitializer)second.Resolve(typeof(ICurrentUserInitializer));
            actor.ReceivedCalls().ShouldBeEmpty();
        }

        worker.Current.ShouldBeSameAs(worker.Caller);
    }

    [Theory]
    [InlineData("{private-report-content", null)]
    [InlineData("""{"id":"acme","Id":"globex"}""", null)]
    [InlineData("""{"name":"private-report-content"}""", null)]
    [InlineData("\"acme\\n\"", null)]
    [InlineData("\" \"", null)]
    [InlineData("\"acme\"", """{"id":"operator-7"}""")]
    [InlineData("\"acme\"", "123")]
    public void Invalid_identity_is_rejected_before_scope_creation_without_echoing_input(string tenant, string? actor)
    {
        var factory = Substitute.For<IServiceScopeFactory>();
        var run = JobContexts.Performing(tenant, actor);

        var error = Should.Throw<InvalidOperationException>(() => new GhaylJobActivator(factory).BeginScope(run));

        error.InnerException.ShouldBeNull();
        error.Message.ShouldNotContain(JobContexts.Payload);
        factory.DidNotReceive().CreateScope();
    }

    [Theory]
    [InlineData(null, true, true)]
    [InlineData("ACME", true, true)]
    [InlineData("acme", false, true)]
    [InlineData("acme", true, false)]
    public void Store_must_confirm_requested_id_activity_and_validity(string? id, bool active, bool valid)
    {
        using var worker = new Worker();
        var expiry = valid ? DateTime.MaxValue : DateTime.MinValue;
        var returned = id is null ? null : new AppTenantInfo(id, id)
        {
            IsActive = active,
            ValidUpto = expiry
        };
        worker.Store.GetAsync("acme").Returns(returned);
        var run = JobContexts.Performing("\"acme\"", "\"operator-7\"");

        Should.Throw<InvalidOperationException>(() => worker.Activator.BeginScope(run));

        worker.Current.ShouldBeSameAs(worker.Caller);
    }

    [Fact]
    public void Worker_without_a_setter_cannot_run_under_an_ambient_tenant()
    {
        var ambient = new StaticMultiTenantContextAccessor<AppTenantInfo>(new AppTenantInfo("globex", "globex"));
        using var provider = new ServiceCollection()
            .AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(ambient)
            .BuildServiceProvider();
        var activator = new GhaylJobActivator(provider.GetRequiredService<IServiceScopeFactory>());
        var run = JobContexts.Performing();

        Should.Throw<InvalidOperationException>(() => activator.BeginScope(run));

        ambient.MultiTenantContext.TenantInfo!.Id.ShouldBe("globex");
    }

    [Fact]
    public void Cancellation_before_activation_skips_storage_and_scope_creation()
    {
        var factory = Substitute.For<IServiceScopeFactory>();
        var run = JobContexts.Performing(cancellation: new JobCancellationToken(true));

        Should.Throw<OperationCanceledException>(() => new GhaylJobActivator(factory).BeginScope(run));

        run.Connection.ReceivedCalls().ShouldBeEmpty();
        factory.DidNotReceive().CreateScope();
    }

    [Fact]
    public void Cancellation_during_tenant_lookup_restores_the_previous_context()
    {
        using var worker = new Worker();
        using var stop = new CancellationTokenSource();
        var token = Substitute.For<IJobCancellationToken>();
        token.When(t => t.ThrowIfCancellationRequested()).Do(_ => stop.Token.ThrowIfCancellationRequested());
        worker.Store.GetAsync("acme").Returns(_ =>
        {
            stop.Cancel();
            return worker.ActiveTenant;
        });
        var run = JobContexts.Performing("\"acme\"", "\"operator-7\"", token);

        Should.Throw<OperationCanceledException>(() => worker.Activator.BeginScope(run));

        worker.Current.ShouldBeSameAs(worker.Caller);
    }

    [Fact]
    public void Failed_resolution_releases_the_job_and_its_scoped_dependency_only_once()
    {
        using var worker = new Worker();
        using var scope = worker.Activator.BeginScope(JobContexts.Performing("\"acme\""));
        scope.Resolve(typeof(Report));

        Should.Throw<InvalidOperationException>(() => scope.Resolve(typeof(IProgress<string>)));

        worker.Current.ShouldBeSameAs(worker.Caller);
        scope.Dispose();
        worker.Releases.ShouldBe(["job", "scope"]);
        Should.Throw<ObjectDisposedException>(() => scope.Resolve(typeof(Report)));
    }

    [Fact]
    public void Throwing_async_disposer_does_not_skip_earlier_jobs_scope_or_tenant_restoration()
    {
        using var worker = new Worker();
        using var scope = worker.Activator.BeginScope(JobContexts.Performing("\"acme\""));
        scope.Resolve(typeof(Report));
        scope.Resolve(typeof(FaultingReport));

        var failure = Should.Throw<AggregateException>(scope.Dispose);

        failure.InnerExceptions.ShouldHaveSingleItem().ShouldBeOfType<InvalidOperationException>();
        worker.Releases.ShouldBe(["fault", "job", "scope"]);
        worker.Current.ShouldBeSameAs(worker.Caller);
    }

    private sealed class Worker : IDisposable
    {
        private readonly AsyncLocalMultiTenantContextAccessor<AppTenantInfo> _accessor = new();
        private readonly IMultiTenantContext _previous;
        private readonly ServiceProvider _provider;

        public Worker()
        {
            _previous = Current;
            ((IMultiTenantContextSetter)_accessor).MultiTenantContext = Caller;
            Store.GetAsync("acme").Returns(ActiveTenant);
            _provider = new ServiceCollection()
                .AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(_accessor)
                .AddSingleton<IMultiTenantContextSetter>(_accessor)
                .AddSingleton(Store)
                .AddScoped(_ => Substitute.For<ICurrentUserInitializer>())
                .AddScoped(_ => new Trace(Releases))
                .BuildServiceProvider(validateScopes: true);
            Activator = new GhaylJobActivator(_provider.GetRequiredService<IServiceScopeFactory>());
        }

        public IMultiTenantContext<AppTenantInfo> Current => _accessor.MultiTenantContext;
        public IMultiTenantContext<AppTenantInfo> Caller { get; } =
            new MultiTenantContext<AppTenantInfo>(new AppTenantInfo("globex", "globex"));
        public AppTenantInfo ActiveTenant { get; } = new("acme", "alias") { IsActive = true, ValidUpto = DateTime.MaxValue };
        public IMultiTenantStore<AppTenantInfo> Store { get; } = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
        public List<string> Releases { get; } = [];
        public GhaylJobActivator Activator { get; }

        public void Dispose()
        {
            ((IMultiTenantContextSetter)_accessor).MultiTenantContext = _previous;
            _provider.Dispose();
        }
    }

    private sealed class Trace(List<string> releases) : IDisposable
    {
        public void Record(string name) => releases.Add(name);
        public void Dispose() => Record("scope");
    }

    private sealed class Report(PerformContext context, IMultiTenantContextAccessor<AppTenantInfo> accessor, Trace trace)
        : IDisposable
    {
        public PerformContext Context { get; } = context;
        public AppTenantInfo? Tenant { get; } = accessor.MultiTenantContext.TenantInfo;
        public Trace Trace { get; } = trace;
        public void Dispose() => Trace.Record("job");
    }

    private sealed class FaultingReport(Trace trace) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            trace.Record("fault");
            return ValueTask.FromException(new InvalidOperationException("Disposal failed"));
        }
    }
}
