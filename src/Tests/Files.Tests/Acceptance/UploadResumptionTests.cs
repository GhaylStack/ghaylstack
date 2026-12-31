using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;
using static Files.Tests.Acceptance.UploadRequestScope;

namespace Files.Tests.Acceptance;

public sealed class UploadResumptionTests
{
    public enum Boundary { Owner, Capacity, Signature, Save }

    [Theory]
    [InlineData(Boundary.Owner)]
    [InlineData(Boundary.Capacity)]
    [InlineData(Boundary.Signature)]
    [InlineData(Boundary.Save)]
    public async Task HandlerDoesNotAddContextPostsBeyondTheDelayedDependency(Boundary waitAt)
    {
        var preview = new DeferredPreview();
        using var scope = new UploadRequestScope(admission: waitAt == Boundary.Capacity ? preview : null);
        await scope.InitializeAsync();
        var expectedPosts = waitAt == Boundary.Save ? await MeasureProviderPostsAsync() : 0;
        var caller = new CountingContext();
        var release = Defer(scope, waitAt, preview);
        var token = Stop;
        var previous = SynchronizationContext.Current;
        Task<PresignedUploadResponse> pending;
        try
        {
            SynchronizationContext.SetSynchronizationContext(caller);
            pending = scope.Handler.Handle(Sample, token).AsTask();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        // The dependency cannot finish until the handler has returned to the caller.
        var suspended = !pending.IsCompleted;
        release();
        var response = await pending.WaitAsync(TimeSpan.FromSeconds(10), token);
        Assert.True(suspended);
        await scope.ReadPendingAsync(response);
        Assert.Equal(expectedPosts, caller.Posts);
    }

    // The provider can resume its own save on the calling context. Measure that separately
    // with the same interceptor and async save API, without instantiating an upload request.
    private static async Task<int> MeasureProviderPostsAsync()
    {
        using var control = new UploadRequestScope();
        await control.InitializeAsync();
        var delay = new TaskCompletionSource<InterceptionResult<int>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        control.DeferSave(delay.Task);
        var caller = new CountingContext();
        var previous = SynchronizationContext.Current;
        var token = Stop;
        Task<int> saving;
        try
        {
            SynchronizationContext.SetSynchronizationContext(caller);
            saving = control.SaveControlAsync(token);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        var suspended = !saving.IsCompleted;
        delay.SetResult(default);
        Assert.Equal(0, await saving.WaitAsync(TimeSpan.FromSeconds(10), token));
        Assert.True(suspended);
        return caller.Posts;
    }

    private static Action Defer(UploadRequestScope scope, Boundary waitAt, DeferredPreview preview)
    {
        const TaskCreationOptions separate = TaskCreationOptions.RunContinuationsAsynchronously;
        switch (waitAt)
        {
            case Boundary.Owner:
                var decision = new TaskCompletionSource<bool>(separate);
                scope.Ticket.CanAttachAsync(Owner, Actor.ToString("D"), Stop).Returns(decision.Task);
                return () => decision.SetResult(true);
            case Boundary.Capacity:
                return preview.Release;
            case Boundary.Signature:
                var signature = new TaskCompletionSource<PresignedUploadUrl>(separate);
                scope.Storage.GenerateUploadUrlAsync(Arg.Any<string>(), Arg.Any<string>(),
                    DocumentLimit, Arg.Any<TimeSpan>(), Stop).Returns(signature.Task);
                return () => signature.SetResult(scope.Grant);
            case Boundary.Save:
                var save = new TaskCompletionSource<InterceptionResult<int>>(separate);
                scope.DeferSave(save.Task);
                return () => save.SetResult(default);
            default:
                throw new ArgumentOutOfRangeException(nameof(waitAt));
        }
    }

    private sealed class DeferredPreview : IQuotaService
    {
        private readonly TaskCompletionSource<QuotaCheckResult> _source =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal void Release() => _source.SetResult(QuotaCheckResult.Unlimited(QuotaResource.StorageBytes, 5));

        public ValueTask<QuotaCheckResult> CheckAsync(
            string tenantId, QuotaResource resource, long amount, CancellationToken ct = default)
        {
            Assert.Equal(Tenant, tenantId);
            Assert.Equal(QuotaResource.StorageBytes, resource);
            Assert.Equal(Sample.SizeBytes, amount);
            Assert.Equal(Stop, ct);
            return new(_source.Task);
        }

        public ValueTask<QuotaCheckResult> CheckAndRecordAsync(
            string tenantId, QuotaResource resource, long amount, CancellationToken ct = default) =>
            throw new InvalidOperationException("A grant may only preview storage.");

        public ValueTask<long> RecordAsync(
            string tenantId, QuotaResource resource, long amount, CancellationToken ct = default) =>
            throw new InvalidOperationException("Unexpected storage charge.");

        public ValueTask<long> GetCurrentAsync(
            string tenantId, QuotaResource resource, CancellationToken ct = default) =>
            throw new InvalidOperationException("Unexpected current usage lookup.");

        public ValueTask<long> GetForPeriodAsync(
            string tenantId, QuotaResource resource, int year, int month, CancellationToken ct = default) =>
            throw new InvalidOperationException("Unexpected period lookup.");
    }

    // Keep captured continuations runnable so a regression fails with a count, never a blocked thread.
    private sealed class CountingContext : SynchronizationContext
    {
        private int _posts;
        internal int Posts => Volatile.Read(ref _posts);

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _posts);
            base.Post(d, state);
        }
    }
}
