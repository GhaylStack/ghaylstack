using GhaylStack.Framework.Jobs;
using Hangfire;
using Hangfire.Client;
using Hangfire.Common;
using Hangfire.Logging;
using Hangfire.Server;
using Hangfire.States;
using Hangfire.Storage;

namespace Framework.Tests.Jobs;

[Collection<HangfireDiagnostics>]
public sealed class LogJobFilterTests
{
    [Fact]
    public void Lifecycle_records_metadata_without_payloads_or_parameter_writes()
    {
        using var log = new Capture();
        var filter = new LogJobFilter();
        var creation = JobContexts.Creating();
        creation.SetJobParameter("RecurringJobId", "daily:summary");
        creation.SetJobParameter("tenant", JobContexts.Payload);
        var run = JobContexts.Performing();
        run.Connection.GetJobParameter(JobContexts.Id, "RecurringJobId").Returns("\"daily:summary\"");
        var failure = new InvalidOperationException(JobContexts.Payload);
        using var transaction = Substitute.For<IWriteOnlyTransaction>();
        var applied = new ApplyStateContext(run.Storage, run.Connection, transaction,
            run.BackgroundJob, new FailedState(failure), "Processing");

        filter.OnCreating(creation);
        filter.OnCreated(new CreatedContext(creation, run.BackgroundJob, false, null));
        filter.OnPerforming(new PerformingContext(run));
        filter.OnPerformed(new PerformedContext(run, JobContexts.Payload, false, failure));
        filter.OnStateElection(new ElectStateContext(applied));
        filter.OnStateUnapplied(applied, transaction);
        filter.OnStateApplied(applied, transaction);

        log.Entries.Count.ShouldBe(7);
        log.Entries[0].Message.ShouldContain("method=Report");
        log.Entries[1].Message.ShouldContain("RecurringJobId=daily:summary");
        log.Entries[2].Message.ShouldContain("id=report-42");
        log.Entries[2].Message.ShouldContain("queue=default");
        log.Entries[2].Message.ShouldContain("arguments=[(redacted)]");
        log.Entries[3].Message.ShouldContain("success=False");
        log.Entries[4].Level.ShouldBe(LogLevel.Warn);
        log.Entries[4].Message.ShouldContain("exception=InvalidOperationException");
        log.Entries[5].Message.ShouldContain("previous=Processing");
        log.Entries[6].Message.ShouldContain("current=Failed");
        log.Entries.ShouldAllBe(entry => entry.Error == null &&
            !entry.Message.Contains(JobContexts.Payload, StringComparison.Ordinal));
        creation.Parameters.Count.ShouldBe(2);
        creation.Parameters["tenant"].ShouldBe(JobContexts.Payload);
        run.Connection.DidNotReceiveWithAnyArgs().SetJobParameter(default!, default!, default!);
        transaction.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public void Unsafe_labels_are_redacted_and_snapshot_avoids_storage_reads()
    {
        using var log = new Capture();
        var filter = new LogJobFilter();
        var job = Job.FromExpression<IProgress<string?>>(p => p.Report(null), "email");
        var snapshot = new Dictionary<string, string> { ["RecurringJobId"] = "\"unsafe\\nvalue\"" };
        var background = new BackgroundJob(new string('x', 97), job, DateTime.UtcNow, snapshot);
        var run = JobContexts.Performing(backgroundJob: background);

        filter.OnPerforming(new PerformingContext(run));

        var entry = log.Entries.ShouldHaveSingleItem();
        entry.Message.ShouldContain("id=(redacted)");
        entry.Message.ShouldContain("RecurringJobId=(redacted)");
        entry.Message.ShouldContain("queue=email");
        entry.Message.ShouldContain("arguments=[null]");
        entry.Message.ShouldNotContain("unsafe");
        run.Connection.DidNotReceiveWithAnyArgs().GetJobParameter(default!, default!);
    }

    [Fact]
    public void Unavailable_parameter_and_throwing_logger_do_not_change_the_job_outcome()
    {
        using var log = new Capture();
        var filter = new LogJobFilter();
        var run = JobContexts.Performing();
        run.Connection.GetJobParameter(JobContexts.Id, "RecurringJobId")
            .Returns<string>(_ => throw new InvalidOperationException(JobContexts.Payload));
        var performing = new PerformingContext(run);

        filter.OnPerforming(performing);

        var entry = log.Entries.ShouldHaveSingleItem();
        entry.Message.ShouldContain("RecurringJobId=(unavailable)");
        entry.Message.ShouldNotContain(JobContexts.Payload);
        performing.Canceled.ShouldBeFalse();

        log.ThrowOnWrite = true;
        var performed = new PerformedContext(run, null, false, new InvalidOperationException());
        filter.OnPerformed(performed);
        log.Attempts.ShouldBe(2);
        performed.ExceptionHandled.ShouldBeFalse();
    }

    [Fact]
    public void Successful_execution_has_no_failure_warning_and_keeps_results_private()
    {
        using var log = new Capture();
        var filter = new LogJobFilter();
        var run = JobContexts.Performing();
        using var transaction = Substitute.For<IWriteOnlyTransaction>();
        var applied = new ApplyStateContext(run.Storage, run.Connection, transaction,
            run.BackgroundJob, new SucceededState(JobContexts.Payload, 0, 0), "Processing");

        filter.OnPerformed(new PerformedContext(run, JobContexts.Payload, false, null));
        filter.OnStateElection(new ElectStateContext(applied));

        var entry = log.Entries.ShouldHaveSingleItem();
        entry.Level.ShouldBe(LogLevel.Debug);
        entry.Message.ShouldContain("success=True");
        entry.Message.ShouldNotContain(JobContexts.Payload);
    }

    [Fact]
    public void Canceled_execution_is_not_reported_as_successful()
    {
        using var log = new Capture();
        var run = JobContexts.Performing();

        new LogJobFilter().OnPerformed(new PerformedContext(run, null, canceled: true, exception: null));

        var entry = log.Entries.ShouldHaveSingleItem();
        entry.Message.ShouldContain("id=report-42");
        entry.Message.ShouldNotContain("success=True");
        entry.Message.ShouldContain("success=False");
    }

    [Fact]
    public void Redaction_does_not_call_the_payload_formatter()
    {
        using var log = new Capture();
        var payload = new RecordingPayload();
        var job = Job.FromExpression<IProgress<object>>(p => p.Report(payload));
        var run = JobContexts.Performing(backgroundJob: new BackgroundJob(JobContexts.Id, job, DateTime.UtcNow));

        new LogJobFilter().OnPerforming(new PerformingContext(run));

        payload.Rendered.ShouldBeFalse();
        log.Entries.ShouldHaveSingleItem().Message.ShouldContain("arguments=[(redacted)]");
    }

    private sealed class RecordingPayload
    {
        public bool Rendered { get; private set; }

        public override string ToString()
        {
            Rendered = true;
            return JobContexts.Payload;
        }
    }

    private sealed class Capture : ILogProvider, ILog, IDisposable
    {
        public Capture() => LogProvider.SetCurrentLogProvider(this);

        public List<(LogLevel Level, string Message, Exception? Error)> Entries { get; } = [];
        public bool ThrowOnWrite { get; set; }
        public int Attempts { get; private set; }

        public ILog GetLogger(string name) => this;

        public bool Log(LogLevel logLevel, Func<string>? messageFunc, Exception? exception = null)
        {
            if (messageFunc is not null)
            {
                Attempts++;
                if (ThrowOnWrite)
                {
                    throw new InvalidOperationException("Log sink unavailable");
                }

                Entries.Add((logLevel, messageFunc(), exception));
            }

            return true;
        }

        public void Dispose() => LogProvider.SetCurrentLogProvider(null);
    }
}
