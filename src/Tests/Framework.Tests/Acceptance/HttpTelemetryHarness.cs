using System.Diagnostics.Tracing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Metrics;

namespace Framework.Tests.Acceptance;

// SDK listeners and the runtime's HTTP diagnostics are process-wide.
[CollectionDefinition(DisableParallelization = true)]
public sealed class HttpTelemetryCollection;

internal static class HttpTelemetryHost
{
    internal static HostApplicationBuilder Empty() =>
        Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });

    internal static HostApplicationBuilder Configured(bool histograms, bool custom = true)
    {
        var builder = Empty();
        Configure(builder.Configuration, histograms, custom);
        return builder;
    }

    internal static void Configure(IConfiguration configuration, bool histograms, bool custom = true)
    {
        configuration["OpenTelemetryOptions:Enabled"] = "true";
        configuration["OpenTelemetryOptions:Metrics:Enabled"] = "true";
        configuration["OpenTelemetryOptions:Tracing:Enabled"] = "false";
        configuration["OpenTelemetryOptions:Exporter:Otlp:Enabled"] = "false";
        configuration["OpenTelemetryOptions:Http:Histograms:Enabled"] = histograms.ToString();
        if (custom)
        {
            const string path = "OpenTelemetryOptions:Http:Histograms:BucketBoundaries:";
            configuration[path + "2"] = "1";
            configuration[path + "0"] = "0.02";
            configuration[path + "1"] = "0.4";
        }

        Assert.Null(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]);
        Assert.Null(configuration["OpenTelemetryOptions:Exporter:Otlp:Endpoint"]);
    }
}

// Observe even HTTP calls made outside IHttpClientFactory. Keep this listener
// alive through provider shutdown, when an exporter could perform a final flush.
internal sealed class HttpTelemetryTraffic : EventListener
{
    private int requests;
    private int connections;

    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (eventSource.Name is "System.Net.Http" or "System.Net.Sockets")
        {
            EnableEvents(eventSource, EventLevel.Informational);
        }
    }

    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        if (eventData.EventSource.Name == "System.Net.Http" && eventData.EventName == "RequestStart")
        {
            Interlocked.Increment(ref requests);
        }

        if (eventData.EventSource.Name == "System.Net.Sockets" && eventData.EventName == "ConnectStart")
        {
            Interlocked.Increment(ref connections);
        }
    }

    internal void AssertNoRequests()
    {
        Assert.Equal(0, Volatile.Read(ref requests));
        Assert.Equal(0, Volatile.Read(ref connections));
    }
}

internal sealed record HttpHistogramPoint(
    string Meter, string Instrument, string? Unit, long Count, double Sum, double[] Bounds, long[] Counts);

// MetricPoint and its bucket enumerator refer to reusable SDK storage. Copy
// values inside Export. No periodic reader or external exporter is installed.
internal sealed class HttpMetricCapture(params string[] meters) : BaseExporter<Metric>
{
    internal List<HttpHistogramPoint> Histograms { get; } = [];
    internal List<(string Meter, string Instrument, long Value)> Counters { get; } = [];

    public override ExportResult Export(in Batch<Metric> batch)
    {
        foreach (var metric in batch)
        {
            if (!meters.Contains(metric.MeterName, StringComparer.Ordinal))
            {
                continue;
            }

            foreach (ref readonly var point in metric.GetMetricPoints())
            {
                if (metric.MetricType == MetricType.LongSum)
                {
                    Counters.Add((metric.MeterName, metric.Name, point.GetSumLong()));
                }
                else if (metric.MetricType == MetricType.Histogram)
                {
                    Capture(metric, in point);
                }
            }
        }

        return ExportResult.Success;
    }

    private void Capture(Metric metric, in MetricPoint point)
    {
        var bounds = new List<double>();
        var counts = new List<long>();
        foreach (var bucket in point.GetHistogramBuckets())
        {
            bounds.Add(bucket.ExplicitBound);
            counts.Add(bucket.BucketCount);
        }

        Histograms.Add(new HttpHistogramPoint(metric.MeterName, metric.Name, metric.Unit,
            point.GetHistogramCount(), point.GetHistogramSum(), [.. bounds], [.. counts]));
    }
}
