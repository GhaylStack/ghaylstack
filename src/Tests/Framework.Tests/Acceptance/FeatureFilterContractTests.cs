using GhaylStack.Framework.Web.FeatureFlags;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FeatureManagement;

namespace Framework.Tests.Acceptance;

public sealed class FeatureFilterContractTests
{
    private const string Feature = "  Alpha.V2  ";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task NamedRouteUsesItsCurrentScopeAndLeavesOtherRoutesAlone()
    {
        await using var services = new ServiceCollection().AddLogging().AddRouting()
            .AddScoped<IFeatureManager>(_ => new Decisions()).BuildServiceProvider(validateScopes: true);
        var routes = new Routes(services);
        var metadata = new object();
        var executions = 0;
        var builder = routes.MapGet("/guarded", () =>
        {
            executions++;
            return Results.NoContent();
        }).WithName("guarded").WithMetadata(metadata).RequireAuthorization("tenant-member");
        Assert.Same(builder, builder.RequireFeature(featureName: Feature));
        routes.MapGet("/other", () => Results.NoContent()).WithName("other");
        var guarded = routes.Named("guarded");
        Assert.Contains(metadata, guarded.Metadata);
        Assert.Equal("tenant-member", Assert.Single(guarded.Metadata.GetOrderedMetadata<IAuthorizeData>()).Policy);

        await using var first = services.CreateAsyncScope();
        await using var second = services.CreateAsyncScope();
        var off = Assert.IsType<Decisions>(first.ServiceProvider.GetRequiredService<IFeatureManager>());
        var on = Assert.IsType<Decisions>(second.ServiceProvider.GetRequiredService<IFeatureManager>());
        off.Check = _ => Task.FromResult(false);
        on.Check = _ => Task.FromResult(true);
        await ExpectResponseAsync(routes.Named("other"), first.ServiceProvider, StatusCodes.Status204NoContent);
        Assert.Empty(off.Queries);
        Assert.Empty(on.Queries);
        await ExpectResponseAsync(guarded, first.ServiceProvider, StatusCodes.Status404NotFound);
        Assert.Equal(0, executions);
        await ExpectResponseAsync(guarded, second.ServiceProvider, StatusCodes.Status204NoContent);
        Assert.Equal(1, executions);
        Assert.Equal(Feature, Assert.Single(off.Queries));
        Assert.Equal(Feature, Assert.Single(on.Queries));
    }

    [Fact]
    public async Task FilterOrderPreservesDenialsAndRepeatedRegistrations()
    {
        var manager = new Decisions();
        await using var services = Provider(manager);
        var routes = new Routes(services);
        var executions = 0;
        IResult Endpoint()
        {
            executions++;
            return Results.NoContent();
        }

        static ValueTask<object?> Deny(EndpointFilterInvocationContext _, EndpointFilterDelegate __) =>
            ValueTask.FromResult<object?>(TypedResults.StatusCode(StatusCodes.Status403Forbidden));

        routes.MapGet("/before", Endpoint).WithName("before").AddEndpointFilter(Deny).RequireFeature(Feature);
        routes.MapGet("/after", Endpoint).WithName("after").RequireFeature(Feature).AddEndpointFilter(Deny);
        routes.MapGet("/double", Endpoint).WithName("double").RequireFeature(Feature).RequireFeature(Feature);
        routes.MapGet("/chain", Endpoint).WithName("chain").RequireFeature("first").RequireFeature("second");
        Assert.Empty(manager.Queries);
        await ExpectResponseAsync(routes.Named("before"), services, StatusCodes.Status403Forbidden);
        Assert.Empty(manager.Queries);
        await ExpectResponseAsync(routes.Named("after"), services, StatusCodes.Status403Forbidden);
        Assert.Equal(Feature, Assert.Single(manager.Queries));
        Assert.Equal(0, executions);
        await ExpectResponseAsync(routes.Named("double"), services, StatusCodes.Status204NoContent);
        Assert.Equal([Feature, Feature, Feature], manager.Queries);
        manager.Check = name => Task.FromResult(name != "first");
        await ExpectResponseAsync(routes.Named("chain"), services, StatusCodes.Status404NotFound);
        Assert.Equal([Feature, Feature, Feature, "first"], manager.Queries);
        Assert.Equal(1, executions);
    }

    [Fact]
    public async Task SharedFilterSeparatesConcurrentScopesWhileOneDecisionIsPending()
    {
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = new Decisions { Check = _ => { entered.TrySetResult(); return pending.Task; } };
        var fast = new Decisions();
        await using var tenantA = Provider(slow);
        await using var tenantB = Provider(fast);
        var a = Invocation(tenantA, "tenant-a");
        var b = Invocation(tenantB, "tenant-b");
        var gate = new FeatureGateEndpointFilter(featureName: Feature);
        Assert.IsAssignableFrom<IEndpointFilter>(gate);
        var observed = new List<EndpointFilterInvocationContext>();
        var denial = TypedResults.StatusCode(StatusCodes.Status403Forbidden);
        ValueTask<object?> Next(EndpointFilterInvocationContext context)
        {
            observed.Add(context);
            return ValueTask.FromResult<object?>(denial);
        }

        async Task<object?> InvokeAsync(EndpointFilterInvocationContext context) =>
            await gate.InvokeAsync(context, Next);
        var held = InvokeAsync(a);
        await entered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        Assert.False(held.IsCompleted);
        Assert.Empty(observed);
        try
        {
            var allowed = InvokeAsync(b);
            Assert.Same(denial, await allowed.WaitAsync(Timeout, TestContext.Current.CancellationToken));
            Assert.False(held.IsCompleted);
        }
        finally
        {
            pending.TrySetResult(false);
        }

        var missing = Assert.IsType<NotFound>(await held.WaitAsync(Timeout, TestContext.Current.CancellationToken));
        Assert.Same(b, Assert.Single(observed));
        Assert.Equal("tenant-b", b.GetArgument<string>(0));
        Assert.Equal(Feature, Assert.Single(slow.Queries));
        Assert.Equal(Feature, Assert.Single(fast.Queries));
        Assert.Equal(StatusCodes.Status200OK, a.HttpContext.Response.StatusCode);
        await using var body = new MemoryStream();
        a.HttpContext.Response.Body = body;
        await missing.ExecuteAsync(a.HttpContext);
        Assert.Equal(StatusCodes.Status404NotFound, a.HttpContext.Response.StatusCode);
        Assert.Equal(0, body.Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PendingDelegatePreservesResultArgumentsAndAbortedRequest(bool returnNull)
    {
        var manager = new Decisions();
        await using var services = Provider(manager);
        var gate = new FeatureGateEndpointFilter(Feature);
        var marker = new object();
        var context = Invocation(services, marker);
        var http = context.HttpContext;
        http.RequestAborted = new CancellationToken(canceled: true);
        http.Items["tenant"] = "synthetic";
        var completed = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var result = gate.InvokeAsync(context: context, next: current =>
        {
            calls++;
            Assert.Same(context, current);
            Assert.Same(marker, Assert.Single(current.Arguments));
            Assert.Same(http, current.HttpContext);
            entered.TrySetResult();
            return new ValueTask<object?>(completed.Task);
        }).AsTask();
        await entered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
        Assert.False(result.IsCompleted);
        var expected = returnNull ? null : new object();
        completed.SetResult(expected);
        Assert.Same(expected, await result.WaitAsync(Timeout, TestContext.Current.CancellationToken));
        Assert.Equal(1, calls);
        Assert.Equal(Feature, Assert.Single(manager.Queries));
        Assert.Equal("synthetic", Assert.Single(http.Items).Value);
        Assert.Same(services, http.RequestServices);
        Assert.True(http.RequestAborted.IsCancellationRequested);
    }

    [Fact]
    public async Task SameRequestCanChangeDecisionAndRepeatSideEffects()
    {
        var outcomes = new Queue<bool>([true, false, true]);
        var manager = new Decisions { Check = _ => Task.FromResult(outcomes.Dequeue()) };
        await using var services = Provider(manager);
        var context = Invocation(services);
        var gate = new FeatureGateEndpointFilter(Feature);
        var calls = 0;
        ValueTask<object?> Next(EndpointFilterInvocationContext _) => ValueTask.FromResult<object?>(++calls);
        Assert.Equal(1, await gate.InvokeAsync(context, Next));
        Assert.IsType<NotFound>(await gate.InvokeAsync(context, Next));
        Assert.Equal(2, await gate.InvokeAsync(context, Next));
        Assert.Equal(2, calls);
        Assert.Equal([Feature, Feature, Feature], manager.Queries);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    [InlineData(" AbC.New/Unknown ")]
    public async Task ManagerOwnsNameValidationIncludingRuntimeNull(string? name)
    {
        var failure = new ArgumentException("Rejected by the configured policy.");
        var manager = new Decisions { Check = _ => Task.FromException<bool>(failure) };
        await using var services = Provider(manager);
        var routes = new Routes(services);
        var calls = 0;
        routes.MapGet("/policy", () => { calls++; return Results.NoContent(); })
            .WithName("policy").RequireFeature(name!);
        var route = routes.Named("policy");
        Assert.Empty(manager.Queries);
        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            route.RequestDelegate!(new DefaultHttpContext { RequestServices = services }));
        Assert.Same(failure, ex);
        Assert.Equal(name, Assert.Single(manager.Queries));
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task ArgumentValidationPrecedesServiceResolution()
    {
        Assert.Equal("builder", Assert.Throws<ArgumentNullException>(() =>
            FeatureGateExtensions.RequireFeature(builder: null!, featureName: Feature)).ParamName);
        var accesses = 0;
        await using var services = new ServiceCollection().AddTransient<IFeatureManager>(_ =>
        {
            accesses++;
            throw new InvalidOperationException();
        }).BuildServiceProvider();
        var gate = new FeatureGateEndpointFilter(Feature);
        var calls = 0;
        ValueTask<object?> Next(EndpointFilterInvocationContext _) => ValueTask.FromResult<object?>(++calls);
        Assert.Equal("context", (await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await gate.InvokeAsync(null!, null!))).ParamName);
        Assert.Equal("context", (await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await gate.InvokeAsync(null!, Next))).ParamName);
        Assert.Equal("next", (await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await gate.InvokeAsync(Invocation(services), null!))).ParamName);
        Assert.Equal(0, calls);
        Assert.Equal(0, accesses);
    }

    [Fact]
    public async Task MissingAndBrokenServicesPreventDispatch()
    {
        var gate = new FeatureGateEndpointFilter(Feature);
        var calls = 0;
        ValueTask<object?> Next(EndpointFilterInvocationContext _) => ValueTask.FromResult<object?>(++calls);
        await using var empty = new ServiceCollection().BuildServiceProvider();
        var missing = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await gate.InvokeAsync(Invocation(empty), Next));
        Assert.Contains(nameof(IFeatureManager), missing.Message, StringComparison.Ordinal);
        var attempts = 0;
        var failure = new InvalidOperationException("Synthetic factory failure.");
        await using var broken = new ServiceCollection().AddTransient<IFeatureManager>(_ =>
        {
            attempts++;
            throw failure;
        }).BuildServiceProvider();
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await gate.InvokeAsync(Invocation(broken), Next)));
        Assert.Equal(1, attempts);
        Assert.Equal(0, calls);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task NoFailureIsRetriedOrConvertedToAResult(bool failManager, bool synchronous)
    {
        var error = new InvalidOperationException("Distinctive failure.");
        var manager = new Decisions();
        if (failManager)
        {
            manager.Check = _ => synchronous ? throw error : Task.FromException<bool>(error);
        }

        await using var services = Provider(manager);
        var gate = new FeatureGateEndpointFilter(Feature);
        var calls = 0;
        var caught = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await gate.InvokeAsync(Invocation(services), _ =>
            {
                calls++;
                return synchronous ? throw error : ValueTask.FromException<object?>(error);
            }));
        Assert.Same(error, caught);
        Assert.Equal(failManager ? 0 : 1, calls);
        Assert.Equal(Feature, Assert.Single(manager.Queries));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CanceledOperationRetainsTheOriginalToken(bool cancelManager)
    {
        using var source = new CancellationTokenSource();
        await source.CancelAsync();
        var manager = new Decisions
        {
            Check = _ => cancelManager ? Task.FromCanceled<bool>(source.Token) : Task.FromResult(true),
        };
        await using var services = Provider(manager);
        var gate = new FeatureGateEndpointFilter(Feature);
        var calls = 0;
        var task = gate.InvokeAsync(Invocation(services), _ =>
        {
            calls++;
            return ValueTask.FromCanceled<object?>(source.Token);
        }).AsTask();
        var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.True(task.IsCanceled);
        Assert.Equal(source.Token, cancellation.CancellationToken);
        Assert.Equal(cancelManager ? 0 : 1, calls);
        Assert.Equal(Feature, Assert.Single(manager.Queries));
    }

    private static DefaultEndpointFilterInvocationContext Invocation(IServiceProvider services, object? argument = null) =>
        new DefaultEndpointFilterInvocationContext(new DefaultHttpContext { RequestServices = services }, argument);

    private static ServiceProvider Provider(Decisions manager) =>
        new ServiceCollection().AddRouting().AddLogging().AddSingleton<IFeatureManager>(manager)
            .BuildServiceProvider(validateScopes: true);

    private static async Task ExpectResponseAsync(RouteEndpoint endpoint, IServiceProvider services, int expected)
    {
        await using var body = new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = services };
        context.SetEndpoint(endpoint);
        context.Response.Body = body;
        await endpoint.RequestDelegate!(context);
        Assert.Equal(expected, context.Response.StatusCode);
        Assert.Equal(0, body.Length);
    }

    private sealed class Decisions : IFeatureManager
    {
        internal List<string?> Queries { get; } = [];
        internal Func<string?, Task<bool>> Check { get; set; } = _ => Task.FromResult(true);

        public Task<bool> IsEnabledAsync(string feature)
        {
            Queries.Add(feature);
            return Check(feature);
        }

        public Task<bool> IsEnabledAsync<TContext>(string feature, TContext context) =>
            throw new InvalidOperationException("Only name-based decisions are permitted.");

        public IAsyncEnumerable<string> GetFeatureNamesAsync() =>
            throw new InvalidOperationException("The gate should decide directly.");
    }

    private sealed class Routes(IServiceProvider services) : IEndpointRouteBuilder
    {
        public IServiceProvider ServiceProvider { get; } = services;
        public ICollection<EndpointDataSource> DataSources { get; } = [];
        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);
        internal RouteEndpoint Named(string name) =>
            DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
                .Single(route => route.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == name);
    }
}
