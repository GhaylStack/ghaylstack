using System.Diagnostics;
using GhaylStack.Framework.Jobs;
using Hangfire.Server;

namespace Framework.Tests.Jobs;

// Both the Hangfire log provider and ActivitySource listeners are process-wide.
[CollectionDefinition(DisableParallelization = true)]
public sealed class HangfireDiagnostics;

[Collection<HangfireDiagnostics>]
public sealed class HangfireTelemetryFilterTests
{
    [Theory]
    [InlineData(false, false, ActivityStatusCode.Ok)]
    [InlineData(true, false, ActivityStatusCode.Error)]
    [InlineData(false, true, ActivityStatusCode.Error)]
    public void One_span_per_execution_records_outcome_and_restores_parent(
        bool canceled, bool fails, ActivityStatusCode expected)
    {
        var stopped = new List<Activity>();
        using var listener = Listen(stopped, ActivitySamplingResult.AllData);
        using var parent = new Activity("caller");
        parent.Start();
        var filter = new HangfireTelemetryFilter();
        var run = JobContexts.Performing();
        var failure = fails ? new InvalidOperationException(JobContexts.Payload) : null;

        filter.OnPerforming(new PerformingContext(run));
        filter.OnPerforming(new PerformingContext(run));
        var completion = new PerformedContext(run, JobContexts.Payload, canceled, failure);
        filter.OnPerformed(completion);
        filter.OnPerformed(completion);

        Activity.Current.ShouldBeSameAs(parent);
        run.Items.ShouldBeEmpty();
        var span = stopped.ShouldHaveSingleItem();
        span.Parent.ShouldBeSameAs(parent);
        span.Status.ShouldBe(expected);
        span.StatusDescription.ShouldBeNull();
        span.GetTagItem("hangfire.job_id").ShouldBe(JobContexts.Id);
        span.GetTagItem("hangfire.job_type").ShouldBe(typeof(IProgress<string>).FullName);
        span.GetTagItem("hangfire.job_method").ShouldBe("Report");
        span.GetTagItem("exception.type").ShouldBe(failure?.GetType().FullName);
        span.DisplayName.ShouldNotContain(JobContexts.Payload);
        span.Tags.ShouldNotContain(tag => tag.Value != null && tag.Value.Contains(JobContexts.Payload, StringComparison.Ordinal));
        span.Events.ShouldBeEmpty();
    }

    [Fact]
    public void Unsampled_execution_leaves_context_and_caller_untouched()
    {
        var stopped = new List<Activity>();
        using var listener = Listen(stopped, ActivitySamplingResult.None);
        using var parent = new Activity("caller");
        parent.Start();
        var filter = new HangfireTelemetryFilter();
        var run = JobContexts.Performing();

        filter.OnPerforming(new PerformingContext(run));
        run.Items.ShouldBeEmpty();
        filter.OnPerformed(new PerformedContext(run, null, false, null));

        Activity.Current.ShouldBeSameAs(parent);
        stopped.ShouldBeEmpty();
    }

    private static ActivityListener Listen(List<Activity> stopped, ActivitySamplingResult sampling)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Ghayl.Hangfire",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => sampling,
            ActivityStopped = stopped.Add
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }
}
