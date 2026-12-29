using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace GhaylStack.Framework.Caching.Telemetry;

public static class CachingTelemetry
{
    public const string ActivitySourceName = "Ghayl.Caching";
    public const string MeterName = "Ghayl.Caching";

    private static readonly Meter Meter = new(MeterName);
    private static readonly ActivitySource Source = new(ActivitySourceName);
    internal static readonly Counter<long> Hits = Meter.CreateCounter<long>("ghayl.cache.hits", "{hit}");
    internal static readonly Counter<long> Misses = Meter.CreateCounter<long>("ghayl.cache.misses", "{miss}");
    internal static readonly Counter<long> Invalidations = Meter.CreateCounter<long>("ghayl.cache.invalidations", "{invalidation}");
    internal static readonly Histogram<double> FactoryDuration = Meter.CreateHistogram<double>("ghayl.cache.factory.duration", "ms");

    internal static bool ObserveReads =>
        Hits.Enabled || Misses.Enabled || FactoryDuration.Enabled || Source.HasListeners();

    internal static Activity? Start(string operation, string address, bool isTag = false)
    {
        var activity = Source.StartActivity(operation, ActivityKind.Internal);
        if (activity?.IsAllDataRequested == true)
        {
            activity.SetTag("cache.system", "ghayl.hybrid");
            activity.SetTag(isTag ? "cache.tag.length" : "cache.key.length", address?.Length ?? 0);
        }

        return activity;
    }
}
