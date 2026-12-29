using System.Net;
using GhaylStack.Framework.Web.FeatureFlags;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FeatureManagement;
using Xunit;

namespace GhaylStack.Framework.Tests.Web;

public sealed class FeatureBoundaryTests
{
    private const string Feature = "Reports.PreviewByRegion";

    [Fact]
    public async Task MappedRouteKeepsItsNameAndRechecksTheFeatureForEachRequest()
    {
        var cancellation = TestContext.Current.CancellationToken;
        var scopes = new List<FeatureProbe>();
        var builder = InMemoryHost();
        builder.Services.AddScoped<IFeatureManager>(_ =>
        {
            var probe = new FeatureProbe(Task.FromResult(scopes.Count == 0));
            scopes.Add(probe);
            return probe;
        });

        await using var app = builder.Build();
        var executions = 0;
        var route = app.MapGet("/reports", (HttpContext request) =>
        {
            executions++;
            var name = request.GetEndpoint()?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName;
            return TypedResults.Text(name);
        }).WithName("regional-reports");
        Assert.Same(route, route.RequireFeature(Feature));
        app.MapGet("/public", () => TypedResults.NoContent());

        await app.StartAsync(cancellation);
        using var client = app.GetTestClient();
        var reports = new Uri("/reports", UriKind.Relative);
        using var visible = await client.GetAsync(reports, cancellation);
        Assert.Equal(HttpStatusCode.OK, visible.StatusCode);
        Assert.Equal("regional-reports", await visible.Content.ReadAsStringAsync(cancellation));

        using var hidden = await client.GetAsync(reports, cancellation);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Empty(await hidden.Content.ReadAsByteArrayAsync(cancellation));
        using var other = await client.GetAsync(new Uri("/public", UriKind.Relative), cancellation);
        Assert.Equal(HttpStatusCode.NoContent, other.StatusCode);

        Assert.Equal(1, executions);
        Assert.Collection(scopes, AssertSingleCheck, AssertSingleCheck);
        Assert.NotSame(scopes[0], scopes[1]);
    }

    [Fact]
    public async Task AnEnabledFeatureRespectsDenialsOnEitherSideOfTheGate()
    {
        static ValueTask<object?> Deny(EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
            ValueTask.FromResult<object?>(TypedResults.StatusCode(StatusCodes.Status403Forbidden));

        var probe = new FeatureProbe(Task.FromResult(true));
        var builder = InMemoryHost();
        builder.Services.AddSingleton<IFeatureManager>(probe);
        await using var app = builder.Build();
        var executions = 0;
        app.MapGet("/before", () => ++executions).AddEndpointFilter(Deny).RequireFeature(Feature);
        app.MapGet("/after", () => ++executions).RequireFeature(Feature).AddEndpointFilter(Deny);

        var cancellation = TestContext.Current.CancellationToken;
        await app.StartAsync(cancellation);
        using var client = app.GetTestClient();
        using var before = await client.GetAsync(new Uri("/before", UriKind.Relative), cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, before.StatusCode);
        Assert.Empty(probe.Names);
        using var after = await client.GetAsync(new Uri("/after", UriKind.Relative), cancellation);
        Assert.Equal(HttpStatusCode.Forbidden, after.StatusCode);
        AssertSingleCheck(probe);
        Assert.Equal(0, executions);
    }

    [Fact]
    public async Task PendingDecisionDoesNotBlockOrAuthorizeAnotherScope()
    {
        var pending = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = new FeatureProbe(pending.Task);
        var ready = new FeatureProbe(Task.FromResult(true));
        using var first = ServicesFor(waiting);
        using var second = ServicesFor(ready);
        var context = Invocation(second);
        var gate = new FeatureGateEndpointFilter(Feature);
        var value = new object();
        var handler = new Handler(Task.FromResult<object?>(value));

        var deferred = InvokeAsync(gate, Invocation(first), handler.Invoke);
        Assert.False(deferred.IsCompleted);
        Assert.Empty(handler.Received);
        var allowed = await InvokeAsync(gate, context, handler.Invoke)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Same(value, allowed);
        Assert.False(deferred.IsCompleted);

        pending.SetResult(false);
        var denied = await deferred.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(StatusCodes.Status404NotFound, Assert.IsAssignableFrom<IStatusCodeHttpResult>(denied).StatusCode);
        Assert.Same(context, Assert.Single(handler.Received));
        AssertSingleCheck(waiting);
        AssertSingleCheck(ready);
    }

    [Fact]
    public async Task DeferredEnablementPreservesTheOriginalInvocationAndNullResult()
    {
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new FeatureProbe(decision.Task);
        using var services = ServicesFor(probe);
        var context = Invocation(services);
        var gate = new FeatureGateEndpointFilter(Feature);
        var handler = new Handler(response.Task);

        var invocation = InvokeAsync(gate, context, handler.Invoke);
        Assert.False(invocation.IsCompleted);
        Assert.Empty(handler.Received);
        decision.SetResult(true);
        await handler.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.False(invocation.IsCompleted);
        response.SetResult(null);
        Assert.Null(await invocation.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Same(context, Assert.Single(handler.Received));
        AssertSingleCheck(probe);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(" Unrecognized.Flag ")]
    public async Task TheManagerOwnsIdentifierValidationAndItsFailureEscapes(string? identifier)
    {
        var failure = new FormatException("Unknown feature.");
        var probe = new FeatureProbe(Task.FromException<bool>(failure));
        using var services = ServicesFor(probe);
        var gate = new FeatureGateEndpointFilter(identifier!);
        var handler = new Handler();

        var error = await Assert.ThrowsAsync<FormatException>(() => InvokeAsync(gate, Invocation(services), handler.Invoke));
        Assert.Same(failure, error);
        Assert.Equal(identifier, Assert.Single(probe.Names));
        Assert.Empty(handler.Received);
    }

    [Fact]
    public async Task MissingFeatureManagerFailsBeforeTheHandlerRuns()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var context = Invocation(services);
        var gate = new FeatureGateEndpointFilter(Feature);
        var handler = new Handler();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => InvokeAsync(gate, context, handler.Invoke));
        Assert.Contains(nameof(IFeatureManager), error.Message, StringComparison.Ordinal);
        Assert.Empty(handler.Received);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancellationRetainsItsTokenAndNeverRetries(bool cancelCheck)
    {
        var canceled = new CancellationToken(canceled: true);
        var probe = new FeatureProbe(cancelCheck ? Task.FromCanceled<bool>(canceled) : Task.FromResult(true));
        using var services = ServicesFor(probe);
        var handler = new Handler(Task.FromCanceled<object?>(canceled));
        var gate = new FeatureGateEndpointFilter(Feature);

        var invocation = InvokeAsync(gate, Invocation(services), handler.Invoke);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => invocation);
        Assert.True(invocation.IsCanceled);
        Assert.Equal(canceled, error.CancellationToken);
        Assert.Equal(cancelCheck ? 0 : 1, handler.Received.Count);
        AssertSingleCheck(probe);
    }

    [Fact]
    public async Task EnabledHandlerFailureReachesTheHostUnchanged()
    {
        var probe = new FeatureProbe(Task.FromResult(true));
        using var services = ServicesFor(probe);
        var context = Invocation(services);
        var failure = new InvalidOperationException("Endpoint failed.");
        var handler = new Handler(Task.FromException<object?>(failure));
        var gate = new FeatureGateEndpointFilter(Feature);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => InvokeAsync(gate, context, handler.Invoke));
        Assert.Same(failure, error);
        Assert.Same(context, Assert.Single(handler.Received));
        AssertSingleCheck(probe);
    }

    [Fact]
    public async Task RequiredArgumentsAreCheckedBeforeServiceLookup()
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var context = Invocation(services);
        var gate = new FeatureGateEndpointFilter(Feature);
        var handler = new Handler();

        Assert.Throws<ArgumentNullException>("builder", () => FeatureGateExtensions.RequireFeature(null!, Feature));
        await Assert.ThrowsAsync<ArgumentNullException>("context", () => InvokeAsync(gate, null!, handler.Invoke));
        await Assert.ThrowsAsync<ArgumentNullException>("next", () => InvokeAsync(gate, context, null!));
        Assert.Empty(handler.Received);
    }

    private static WebApplicationBuilder InMemoryHost()
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseTestServer();
        builder.Services.AddRouting();
        builder.Services.AddLogging();
        return builder;
    }

    private static Task<object?> InvokeAsync(FeatureGateEndpointFilter gate,
        EndpointFilterInvocationContext context, EndpointFilterDelegate next) =>
        gate.InvokeAsync(context, next).AsTask();

    private static ServiceProvider ServicesFor(FeatureProbe probe) => new ServiceCollection()
        .AddSingleton<IFeatureManager>(probe)
        .BuildServiceProvider();

    private static EndpointFilterInvocationContext Invocation(IServiceProvider provider) =>
        EndpointFilterInvocationContext.Create(new DefaultHttpContext { RequestServices = provider });

    private static void AssertSingleCheck(FeatureProbe probe) => Assert.Equal(Feature, Assert.Single(probe.Names));

    private sealed class FeatureProbe(Task<bool> decision) : IFeatureManager
    {
        public List<string> Names { get; } = [];

        public Task<bool> IsEnabledAsync(string feature)
        {
            Names.Add(feature);
            return decision;
        }

        public Task<bool> IsEnabledAsync<TContext>(string feature, TContext context) => throw new NotSupportedException();
        public IAsyncEnumerable<string> GetFeatureNamesAsync() => throw new NotSupportedException();
    }

    private sealed class Handler(Task<object?>? result = null)
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<EndpointFilterInvocationContext> Received { get; } = [];

        public ValueTask<object?> Invoke(EndpointFilterInvocationContext context)
        {
            Received.Add(context);
            Started.TrySetResult();
            return new ValueTask<object?>(result ?? Task.FromResult<object?>(null));
        }
    }
}
