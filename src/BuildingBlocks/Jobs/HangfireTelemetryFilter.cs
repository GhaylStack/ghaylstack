using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Hangfire.Common;
using Hangfire.Server;

namespace GhaylStack.Framework.Jobs;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface | AttributeTargets.Method)]
[SuppressMessage("Naming", "S3376", Justification = "The registered public filter name is part of the jobs contract.")]
public sealed class HangfireTelemetryFilter : JobFilterAttribute, IServerFilter
{
    private const string ActivityKey = "Ghayl.Hangfire.Activity";
    private static readonly ActivitySource Source = new("Ghayl.Hangfire");
    private sealed record Trace(Activity Activity);

    public void OnPerforming(PerformingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!Source.HasListeners() || context.Items.ContainsKey(ActivityKey))
        {
            return;
        }

        var job = context.BackgroundJob?.Job;
        var type = job?.Type;
        var method = job?.Method?.Name;
        var name = type is null || method is null ? "Hangfire.Job" : $"{type.Name}.{method}";
        var activity = Source.StartActivity(name, ActivityKind.Internal);
        if (activity is null)
        {
            return;
        }

        context.Items[ActivityKey] = new Trace(activity);
        activity.SetTag("hangfire.job_id", context.BackgroundJob?.Id);
        activity.SetTag("hangfire.job_type", type?.FullName);
        activity.SetTag("hangfire.job_method", method);
    }

    public void OnPerformed(PerformedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!context.Items.TryGetValue(ActivityKey, out var entry) || entry is not Trace trace)
        {
            return;
        }

        context.Items.Remove(ActivityKey);
        using (var activity = trace.Activity)
        {
            if (context.Exception is { } failure)
            {
                activity.SetTag("exception.type", failure.GetType().FullName);
                activity.SetStatus(ActivityStatusCode.Error);
                return;
            }

            activity.SetStatus(context.Canceled ? ActivityStatusCode.Error : ActivityStatusCode.Ok);
        }
    }
}
