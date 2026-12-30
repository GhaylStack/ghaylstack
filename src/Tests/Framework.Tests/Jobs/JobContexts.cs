using Hangfire;
using Hangfire.Client;
using Hangfire.Common;
using Hangfire.MemoryStorage;
using Hangfire.Server;
using Hangfire.States;
using Hangfire.Storage;

namespace Framework.Tests.Jobs;

internal static class JobContexts
{
    internal const string Id = "report-42";
    internal const string Payload = "private-report-content";

    internal static CreatingContext Creating() =>
        new(new CreateContext(new MemoryStorage(), Substitute.For<IStorageConnection>(),
            Report(), new EnqueuedState()));

    internal static PerformContext Performing(
        string? tenant = null,
        string? actor = null,
        IJobCancellationToken? cancellation = null,
        BackgroundJob? backgroundJob = null)
    {
        var connection = Substitute.For<IStorageConnection>();
        connection.GetJobParameter(Id, "tenant").Returns(tenant);
        connection.GetJobParameter(Id, "userId").Returns(actor);
        return new PerformContext(new MemoryStorage(), connection,
            backgroundJob ?? new BackgroundJob(Id, Report(), DateTime.UtcNow),
            cancellation ?? new JobCancellationToken(false));
    }

    private static Job Report() => Job.FromExpression<IProgress<string>>(target => target.Report(Payload));
}
