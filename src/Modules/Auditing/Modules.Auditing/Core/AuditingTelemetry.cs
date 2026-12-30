using System.Diagnostics.Metrics;

namespace GhaylStack.Modules.Auditing;

public static class AuditingTelemetry
{
    public const string MeterName = "GhaylStack.Modules.Auditing";

    internal static readonly Meter Meter = new(MeterName);

    internal static readonly Counter<long> Published =
        Meter.CreateCounter<long>("ghayl.audit.published", "{event}", "Events admitted to the audit queue.");

    internal static readonly Counter<long> Dropped =
        Meter.CreateCounter<long>("ghayl.audit.dropped", "{event}", "Events discarded before persistence.");

    internal static readonly Counter<long> Flushed =
        Meter.CreateCounter<long>("ghayl.audit.flushed", "{event}", "Events successfully written to the audit sink.");

    internal static readonly Counter<long> FlushFailed =
        Meter.CreateCounter<long>("ghayl.audit.flush_failed", "{batch}", "Batches that exhausted their flush attempts.");

    internal static readonly Counter<long> DeadLettered =
        Meter.CreateCounter<long>("ghayl.audit.dead_lettered", "{event}", "Events sent to the dead-letter sink.");

    internal static readonly Histogram<double> FlushDurationMs =
        Meter.CreateHistogram<double>("ghayl.audit.flush.duration", "ms", "Elapsed time for a batch including retries.");
}
