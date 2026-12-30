using System.Threading.Tasks.Sources;
using GhaylStack.Framework.Web.FeatureFlags;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FeatureManagement;

namespace Framework.Tests.Acceptance;

public sealed class FeatureFilterCompletionTests
{
    private const string Feature = "Export.Summary";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task EnabledGateClassifiesDownstreamFaultsByException(bool cancellation, bool delayed)
    {
        using var source = new CancellationTokenSource();
        Exception failure = cancellation
            ? new OperationCanceledException(source.Token)
            : new InvalidOperationException("Endpoint failed.");
        var manager = new Manager(Task.FromResult(true));
        await using var services = ServicesFor(manager);
        var context = EndpointFilterInvocationContext.Create(new DefaultHttpContext { RequestServices = services });
        var downstream = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!delayed)
        {
            downstream.SetException(failure);
        }

        var calls = 0;
        var gate = new FeatureGateEndpointFilter(Feature);
        // An async test wrapper would itself turn OperationCanceledException into cancellation.
        var invocation = gate.InvokeAsync(context, current =>
        {
            calls++;
            Assert.Same(context, current);
            entered.TrySetResult();
            return new ValueTask<object?>(downstream.Task);
        }).AsTask();
        if (delayed)
        {
            await entered.Task.WaitAsync(Timeout, TestContext.Current.CancellationToken);
            Assert.False(invocation.IsCompleted);
            downstream.SetException(failure);
        }

        if (cancellation)
        {
            var observed = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                invocation.WaitAsync(Timeout, TestContext.Current.CancellationToken));
            Assert.Same(failure, observed);
            Assert.Equal(source.Token, observed.CancellationToken);
            Assert.False(source.IsCancellationRequested);
            Assert.True(invocation.IsCanceled);
        }
        else
        {
            Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() =>
                invocation.WaitAsync(Timeout, TestContext.Current.CancellationToken)));
            Assert.True(invocation.IsFaulted);
        }

        Assert.True(downstream.Task.IsFaulted);
        Assert.Equal(1, calls);
        Assert.Equal(Feature, Assert.Single(manager.Queries));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task OneShotResultIsConsumedOnceWithoutChangingCallerContext(bool delayDecision, bool delayResult)
    {
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var manager = new Manager(decision.Task);
        await using var services = ServicesFor(manager);
        var context = EndpointFilterInvocationContext.Create(new DefaultHttpContext { RequestServices = services });
        var caller = new object();
        var ambient = new AsyncLocal<object?> { Value = caller };
        var result = new OneShot(ambient);
        var expected = new object();
        if (!delayDecision)
        {
            decision.SetResult(true);
        }

        if (!delayResult)
        {
            result.Complete(expected);
        }

        var calls = 0;
        var gate = new FeatureGateEndpointFilter(Feature);
        var invocation = gate.InvokeAsync(context, current =>
        {
            calls++;
            Assert.Same(context, current);
            return result.ReadAsync();
        }).AsTask();
        Assert.Same(caller, ambient.Value);
        if (delayDecision)
        {
            Assert.False(invocation.IsCompleted);
            Assert.Equal(0, calls);
            decision.SetResult(true);
        }

        if (delayResult)
        {
            await result.Subscribed.WaitAsync(Timeout, TestContext.Current.CancellationToken);
            Assert.False(invocation.IsCompleted);
            Assert.Equal(0, result.Consumptions);
            result.Complete(expected);
        }

        Assert.Same(expected, await invocation.WaitAsync(Timeout, TestContext.Current.CancellationToken));
        Assert.Same(caller, ambient.Value);
        Assert.Equal(1, result.Consumptions);
        Assert.Equal(1, calls);
        Assert.Equal(Feature, Assert.Single(manager.Queries));
    }

    private static ServiceProvider ServicesFor(Manager manager) =>
        new ServiceCollection().AddSingleton<IFeatureManager>(manager).BuildServiceProvider();

    private sealed class Manager(Task<bool> decision) : IFeatureManager
    {
        internal List<string> Queries { get; } = [];

        public Task<bool> IsEnabledAsync(string feature)
        {
            Queries.Add(feature);
            return decision;
        }

        public Task<bool> IsEnabledAsync<TContext>(string feature, TContext context) =>
            throw new NotSupportedException();

        public IAsyncEnumerable<string> GetFeatureNamesAsync() => throw new NotSupportedException();
    }

    private sealed class OneShot(AsyncLocal<object?> ambient) : IValueTaskSource<object?>
    {
        private readonly TaskCompletionSource _subscribed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private ManualResetValueTaskSourceCore<object?> _core = new() { RunContinuationsAsynchronously = true };
        private int _consumptions;

        internal Task Subscribed => _subscribed.Task;
        internal int Consumptions => Volatile.Read(ref _consumptions);
        internal ValueTask<object?> ReadAsync() => new(this, _core.Version);
        internal void Complete(object value) => _core.SetResult(value);

        public object? GetResult(short token)
        {
            if (Interlocked.Increment(ref _consumptions) != 1)
            {
                throw new InvalidOperationException("The result was already consumed.");
            }

            ambient.Value = new object();
            return _core.GetResult(token);
        }

        public ValueTaskSourceStatus GetStatus(short token) => _core.GetStatus(token);

        public void OnCompleted(Action<object?> continuation, object? state, short token,
            ValueTaskSourceOnCompletedFlags flags)
        {
            _core.OnCompleted(continuation, state, token, flags);
            _subscribed.TrySetResult();
        }
    }
}
