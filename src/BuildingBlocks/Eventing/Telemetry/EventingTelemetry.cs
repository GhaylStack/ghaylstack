using System.Diagnostics.Metrics;

namespace GhaylStack.Framework.Eventing.Telemetry;

public static class EventingTelemetry
{
    public const string MeterName = "Ghayl.Eventing";
    internal static readonly Meter Meter = new(MeterName);
    internal static readonly Counter<long> OutboxDeadLettered =
        Meter.CreateCounter<long>("ghayl.eventing.outbox.deadlettered", "{message}");
    internal static readonly Counter<long> OutboxRedriven =
        Meter.CreateCounter<long>("ghayl.eventing.outbox.redriven", "{message}");
}
