using System.Diagnostics.Metrics;
using GhaylStack.Framework.Web.Observability.OpenTelemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;

namespace Framework.Tests.Acceptance;

[Collection<HttpTelemetryCollection>]
public sealed class HttpHistogramMetricsTests
{
    private const string InstrumentName = "http.server.duration";

    [Fact]
    public void Custom_seconds_include_exact_upper_edges_and_one_overflow_bucket()
    {
        using var sample = SampleMeter();
        var point = Observe(HttpTelemetryHost.Configured(histograms: true), sample);

        Assert.Equal([0.02, 0.4, 1, double.PositiveInfinity], point.Bounds);
        Assert.Equal([2L, 1, 0, 1], point.Counts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Missing_and_empty_arrays_use_the_same_eight_finite_bounds(bool emptyArray)
    {
        using var sample = SampleMeter();
        var builder = HttpTelemetryHost.Configured(histograms: true, custom: false);
        if (emptyArray)
        {
            using var json = new MemoryStream(
                """{"OpenTelemetryOptions":{"Http":{"Histograms":{"BucketBoundaries":[]}}}}"""u8.ToArray());
            builder.Configuration.AddJsonStream(json);
        }

        var configured = builder.Configuration.GetSection("OpenTelemetryOptions:Http:Histograms:BucketBoundaries");
        Assert.Equal(emptyArray, configured.Exists());
        var point = Observe(builder, sample);
        Assert.Equal([0.01, 0.05, 0.1, 0.25, 0.5, 1, 2, 5, double.PositiveInfinity], point.Bounds);
        Assert.Equal([1L, 1, 0, 0, 1, 0, 1, 0, 0], point.Counts);
    }

    [Fact]
    public void Disabled_view_matches_the_same_sdk_instrument_without_a_view()
    {
        using var sample = SampleMeter();
        var baseline = Observe(HttpTelemetryHost.Empty(), sample, useProduct: false);
        var disabled = Observe(HttpTelemetryHost.Configured(histograms: false), sample);

        Assert.Equal(baseline.Bounds, disabled.Bounds);
        Assert.Equal(baseline.Counts, disabled.Counts);
        Assert.Equal(baseline.Count, disabled.Count);
        Assert.Equal(baseline.Sum, disabled.Sum);
    }

    [Theory]
    [InlineData("OpenTelemetryOptions:Enabled")]
    [InlineData("OpenTelemetryOptions:Metrics:Enabled")]
    public void Disabled_registration_collects_no_application_samples_while_the_reader_is_live(string switchName)
    {
        using var sample = SampleMeter();
        var positive = Observe(HttpTelemetryHost.Configured(histograms: true), sample);
        Assert.Equal([2L, 1, 0, 1], positive.Counts);

        var disabled = HttpTelemetryHost.Configured(histograms: true);
        disabled.Configuration[switchName] = "false";
        Assert.Empty(Collect(disabled, sample, useProduct: true));
    }

    private static Meter SampleMeter() => new($"Framework.Tests.Sample.{Guid.NewGuid():N}");

    private static HttpHistogramPoint Observe(HostApplicationBuilder builder, Meter meter, bool useProduct = true)
    {
        var observed = Assert.Single(Collect(builder, meter, useProduct));
        Assert.Equal(meter.Name, observed.Meter);
        Assert.Equal(InstrumentName, observed.Instrument);
        Assert.Equal("s", observed.Unit);
        Assert.Equal(4L, observed.Count);
        Assert.Equal(1.68, observed.Sum, precision: 12);
        Assert.Equal(observed.Count, observed.Counts.Sum());
        return observed;
    }

    private static HttpHistogramPoint[] Collect(HostApplicationBuilder builder, Meter sample, bool useProduct)
    {
        using var traffic = new HttpTelemetryTraffic();
        using var witness = new Meter($"Framework.Tests.Reader.{Guid.NewGuid():N}");
        using var capture = new HttpMetricCapture(sample.Name, witness.Name);
        using var reader = new BaseExportingMetricReader(capture);
        if (useProduct)
        {
            // Only the application registration can subscribe to the sample in this arm.
            builder.Configuration["OpenTelemetryOptions:Metrics:MeterNames:0"] = sample.Name;
            Assert.Same(builder, builder.AddGhaylOpenTelemetry());
        }

        builder.Services.AddOpenTelemetry().WithMetrics(metrics =>
        {
            metrics.AddMeter(witness.Name).AddReader(reader);
            if (!useProduct)
            {
                metrics.AddMeter(sample.Name);
            }
        });

        HttpHistogramPoint[] samples;
        using (var host = builder.Build())
        {
            var provider = host.Services.GetRequiredService<MeterProvider>();
            var durations = sample.CreateHistogram<double>(InstrumentName, "s");
            var ready = witness.CreateCounter<long>("test.reader.ready");
            ready.Add(1);
            durations.Record(0.01);
            durations.Record(0.02);
            durations.Record(0.4);
            durations.Record(1.25);

            Assert.True(provider.ForceFlush(10_000));
            Assert.Equal((witness.Name, "test.reader.ready", 1L), Assert.Single(capture.Counters));
            samples = [.. capture.Histograms];
        }

        traffic.AssertNoRequests();
        return samples;
    }
}
