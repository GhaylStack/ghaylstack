using System.Diagnostics.CodeAnalysis;
using Hangfire;
using Hangfire.Client;
using Hangfire.Logging;
using Hangfire.Server;
using Hangfire.States;
using Hangfire.Storage;
using LogLevel = Hangfire.Logging.LogLevel;

namespace GhaylStack.Framework.Jobs;

/// <summary>Observes Hangfire transitions without writing job parameters or rendering payloads.</summary>
public class LogJobFilter : IClientFilter, IServerFilter, IElectStateFilter, IApplyStateFilter
{
    private const string Recurrence = "RecurringJobId";
    private const string None = "(none)";
    private const string Unavailable = "(unavailable)";

    public void OnCreating(CreatingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Write(LogLevel.Debug, () => $"Creating job method={context.Job.Method.Name}");
    }

    public void OnCreated(CreatedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Write(LogLevel.Debug, () =>
        {
            context.Parameters.TryGetValue(Recurrence, out object? recurring);
            return $"Created job id={Label(context.BackgroundJob?.Id, "(unknown)")} " +
                $"method={context.Job.Method.Name} {Recurrence}={Label(recurring as string)}";
        });
    }

    public void OnPerforming(PerformingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        Write(LogLevel.Debug, () =>
        {
            var job = context.BackgroundJob;
            string recurring = Observe(() => Label(context.GetJobParameter<string>(Recurrence, allowStale: true)));
            string queue = Label(job.Job.Queue, EnqueuedState.DefaultQueue);
            string arguments = Observe(() => Summarize(job.Job.Args));
            return $"Performing {Identify(job)} {Recurrence}={recurring} queue={queue} arguments={arguments}";
        });
    }

    public void OnPerformed(PerformedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var succeeded = !context.Canceled && context.Exception is null;
        Write(LogLevel.Debug, () => $"Performed {Identify(context.BackgroundJob)} success={succeeded}");
    }

    public void OnStateElection(ElectStateContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.CandidateState is FailedState failure)
        {
            Write(LogLevel.Warn, () =>
                $"Failed {Identify(context.BackgroundJob)} exception={failure.Exception.GetType().Name}");
        }
    }

    public void OnStateApplied(ApplyStateContext context, IWriteOnlyTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(context);
        Write(LogLevel.Debug, () => $"Applied state for {Identify(context.BackgroundJob)} " +
            $"previous={Label(context.OldStateName)} current={Label(context.NewState?.Name)}");
    }

    public void OnStateUnapplied(ApplyStateContext context, IWriteOnlyTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(context);
        Write(LogLevel.Debug, () =>
            $"Unapplied state for {Identify(context.BackgroundJob)} previous={Label(context.OldStateName)}");
    }

    private static string Identify(BackgroundJob job) =>
        $"job id={Label(job.Id, "(unknown)")} method={job.Job.Method.Name}";

    private static string Label(string? value, string missing = None)
    {
        if (string.IsNullOrEmpty(value))
        {
            return missing;
        }

        return value.Length <= 96 && value.All(static c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.' or ':')
            ? value
            : "(redacted)";
    }

    private static string Summarize(IReadOnlyList<object>? arguments)
    {
        if (arguments is null)
        {
            return Unavailable;
        }

        const int limit = 8;
        int count = arguments.Count;
        var slots = new string[Math.Min(count, limit)];
        for (int index = 0; index < slots.Length; index++)
        {
            slots[index] = arguments[index] is null ? "null" : "(redacted)";
        }

        return $"[{string.Join(", ", slots)}]" + (count > limit ? $" (+{count - limit} more)" : string.Empty);
    }

    [SuppressMessage("Design", "CA1031", Justification = "Storage or argument access failures affect only the diagnostic field.")]
    private static string Observe(Func<string> read)
    {
        try
        {
            return read();
        }
        catch (Exception)
        {
            return Unavailable;
        }
    }

    [SuppressMessage("Design", "CA1031", Justification = "A failing log provider must not affect job or transaction outcomes.")]
    private static void Write(LogLevel level, Func<string> message)
    {
        try
        {
            LogProvider.GetLogger(typeof(LogJobFilter)).Log(level, () => Observe(message));
        }
        catch (Exception)
        {
            // There is no safe secondary logger in the filter pipeline.
        }
    }
}
