using System.Diagnostics;
using GhaylStack.Framework.Web.Observability.OpenTelemetry;
using Mediator;
using Xunit;

namespace GhaylStack.Framework.Tests.Mediator;

public sealed class DispatchTelemetryPrivacyTests
{
    private sealed record Lookup(string Key) : IQuery<int>;

    [Fact]
    public async Task NullMessageFailsEvenWithoutListeners()
    {
        using var source = new ActivitySource(nameof(DispatchTelemetryPrivacyTests));
        var behavior = new MediatorTracingBehavior<Lookup, int>(source);
        var token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<ArgumentNullException>("message", () =>
            behavior.Handle(null!, (_, _) => ValueTask.FromResult(1), token).AsTask());
    }

    [Fact]
    public async Task NullHandlerFailsEvenWithoutListeners()
    {
        using var source = new ActivitySource(nameof(DispatchTelemetryPrivacyTests));
        var behavior = new MediatorTracingBehavior<Lookup, int>(source);
        var token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<ArgumentNullException>("next", () =>
            behavior.Handle(new Lookup("item"), null!, token).AsTask());
    }

    [Fact]
    public async Task WithoutAListenerDispatchStillUsesTheSameMessageAndTokenOnce()
    {
        using var source = new ActivitySource(nameof(DispatchTelemetryPrivacyTests));
        var behavior = new MediatorTracingBehavior<Lookup, int>(source);
        var request = new Lookup("item");
        var token = TestContext.Current.CancellationToken;
        var calls = 0;
        var value = await behavior.Handle(request, (message, received) =>
        {
            calls++;
            Assert.Same(request, message);
            Assert.Equal(token, received);
            return ValueTask.FromResult(13);
        }, token);

        Assert.Equal(13, value);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task ChildActivityIsScopedToTheAsyncHandlerAndNeverLeaksIntoItsCaller()
    {
        using var source = new ActivitySource(nameof(DispatchTelemetryPrivacyTests));
        var stopped = new List<Activity>();
        using var listener = Listen(source, stopped, ActivitySamplingResult.AllData);
        using var parent = new Activity("parent");
        parent.Start();
        var behavior = new MediatorTracingBehavior<Lookup, int>(source);
        var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var request = new Lookup("sample-input");
        var token = TestContext.Current.CancellationToken;
        Activity? observed = null;

        var pending = behavior.Handle(request, (message, received) =>
        {
            observed = Activity.Current;
            Assert.Same(request, message);
            Assert.Equal(token, received);
            return new ValueTask<int>(gate.Task.WaitAsync(received));
        }, token);

        Assert.Same(parent, Activity.Current);
        Assert.Empty(stopped);
        gate.SetResult(11);
        Assert.Equal(11, await pending.ConfigureAwait(true));
        var span = Assert.Single(stopped);
        Assert.Same(observed, span);
        Assert.Same(parent, Activity.Current);
        Assert.Same(parent, span.Parent);
        Assert.Equal(ActivityKind.Internal, span.Kind);
        Assert.Equal("Mediator Lookup", span.OperationName);
        Assert.Equal(typeof(Lookup).FullName, span.GetTagItem("mediator.request_type"));
        Assert.Equal(ActivityStatusCode.Ok, span.Status);
        Assert.DoesNotContain(span.TagObjects, tag => Equals(tag.Value, request.Key));
        Assert.Null(span.GetTagItem("exception.type"));
    }

    [Fact]
    public async Task HandlerErrorIsPropagatedWithItsStackWhileTelemetryIsRedacted()
    {
        using var source = new ActivitySource(nameof(DispatchTelemetryPrivacyTests));
        var stopped = new List<Activity>();
        using var listener = Listen(source, stopped, ActivitySamplingResult.AllData);
        var behavior = new MediatorTracingBehavior<Lookup, int>(source);
        var previous = Activity.Current;
        var cause = new InvalidOperationException("synthetic private value");

        async ValueTask<int> ThrowInHandler(Lookup message, CancellationToken cancellationToken)
        {
            await Task.Yield();
            throw cause;
        }

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            behavior.Handle(new Lookup("item"), ThrowInHandler, TestContext.Current.CancellationToken).AsTask());

        Assert.Same(cause, thrown);
        Assert.Contains(nameof(ThrowInHandler), thrown.StackTrace, StringComparison.Ordinal);
        Assert.Same(previous, Activity.Current);
        var span = Assert.Single(stopped);
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Null(span.StatusDescription);
        Assert.Equal(typeof(InvalidOperationException).FullName, span.GetTagItem("exception.type"));
        Assert.Equal("[REDACTED]", span.GetTagItem("exception.message"));
        Assert.DoesNotContain(span.TagObjects, tag => Equals(tag.Value, cause.Message));
        Assert.Empty(span.Events);
    }

    [Fact]
    public async Task CancellationClosesTheSpanAndPreservesTheOriginalToken()
    {
        using var source = new ActivitySource(nameof(DispatchTelemetryPrivacyTests));
        var stopped = new List<Activity>();
        using var listener = Listen(source, stopped, ActivitySamplingResult.AllData);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        var behavior = new MediatorTracingBehavior<Lookup, int>(source);

        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            behavior.Handle(new Lookup("item"), (_, token) => ValueTask.FromCanceled<int>(token), cancellation.Token).AsTask());

        Assert.Equal(cancellation.Token, thrown.CancellationToken);
        var span = Assert.Single(stopped);
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Equal(thrown.GetType().FullName, span.GetTagItem("exception.type"));
    }

    [Fact]
    public async Task DeclinedSamplingDoesNotChangeResultsOrSynchronousErrors()
    {
        using var source = new ActivitySource(nameof(DispatchTelemetryPrivacyTests));
        var stopped = new List<Activity>();
        using var listener = Listen(source, stopped, ActivitySamplingResult.None);
        var behavior = new MediatorTracingBehavior<Lookup, int>(source);
        var token = TestContext.Current.CancellationToken;
        var cause = new InvalidOperationException();

        var value = await behavior.Handle(new Lookup("first"), (_, _) => ValueTask.FromResult(9), token);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            behavior.Handle(new Lookup("second"), (_, _) => throw cause, token).AsTask());

        Assert.Equal(9, value);
        Assert.Same(cause, error);
        Assert.Empty(stopped);
    }

    private static ActivityListener Listen(ActivitySource source, List<Activity> stopped, ActivitySamplingResult sampling)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = candidate => ReferenceEquals(candidate, source),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => sampling,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => sampling,
            ActivityStopped = stopped.Add
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }
}
