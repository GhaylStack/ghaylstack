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
    public async Task ADelayedOperationDoesNotRequireTheCallingContextToResume(Boundary waitAt)
    {
        using var scope = new UploadRequestScope();
        await scope.InitializeAsync();
        var caller = new CountingContext();
        var release = Defer(scope, waitAt);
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
        Assert.Equal(0, caller.Posts);
    }

    private static Action Defer(UploadRequestScope scope, Boundary waitAt)
    {
        const TaskCreationOptions separate = TaskCreationOptions.RunContinuationsAsynchronously;
        switch (waitAt)
        {
            case Boundary.Owner:
                var decision = new TaskCompletionSource<bool>(separate);
                scope.Ticket.CanAttachAsync(Owner, Actor.ToString("D"), Stop).Returns(decision.Task);
                return () => decision.SetResult(true);
            case Boundary.Capacity:
                var preview = new TaskCompletionSource<QuotaCheckResult>(separate);
                SubstituteExtensions.Returns<ValueTask<QuotaCheckResult>>(
                    scope.Quota.CheckAsync(Tenant, QuotaResource.StorageBytes, Sample.SizeBytes, Stop),
                    _ => new ValueTask<QuotaCheckResult>(preview.Task));
                return () => preview.SetResult(QuotaCheckResult.Unlimited(QuotaResource.StorageBytes, 5));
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
