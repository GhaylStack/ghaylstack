using System.Text.Json;
using GhaylStack.Framework.Web.Observability.OpenTelemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Framework.Tests.Acceptance;

[Collection<HttpTelemetryCollection>]
public sealed class HttpHistogramOptionsTests
{
    [Fact]
    public void Empty_configuration_supplies_fresh_enabled_settings_and_a_null_array()
    {
        using var traffic = new HttpTelemetryTraffic();
        var first = Bind(HttpTelemetryHost.Empty());
        var second = Bind(HttpTelemetryHost.Empty());
        Assert.NotSame(first.Http, second.Http);
        Assert.NotSame(first.Http.Histograms, second.Http.Histograms);
        Assert.True(first.Http.Histograms.Enabled);
        Assert.Null(first.Http.Histograms.BucketBoundaries);
        Assert.True(first.Data.FilterEfStatements);
        Assert.True(first.Data.FilterRedisCommands);
        CheckJson(first);

        first.Http.Histograms.Enabled = false;
        first.Http.Histograms.BucketBoundaries = [7];
        Assert.True(second.Http.Histograms.Enabled);
        Assert.Null(second.Http.Histograms.BucketBoundaries);
        traffic.AssertNoRequests();
    }

    [Fact]
    public void Independent_hosts_keep_ordered_seconds_even_when_the_view_is_disabled()
    {
        using var traffic = new HttpTelemetryTraffic();
        var enabled = Bind(HttpTelemetryHost.Configured(histograms: true));
        var disabled = Bind(HttpTelemetryHost.Configured(histograms: false));
        var on = enabled.Http.Histograms;
        var off = disabled.Http.Histograms;
        Assert.NotSame(on, off);
        Assert.True(on.Enabled);
        Assert.False(off.Enabled);
        Assert.NotNull(on.BucketBoundaries);
        Assert.NotNull(off.BucketBoundaries);
        Assert.NotSame(on.BucketBoundaries, off.BucketBoundaries);
        Assert.Equal([0.02, 0.4, 1.0], on.BucketBoundaries);
        Assert.Equal([0.02, 0.4, 1.0], off.BucketBoundaries);
        CheckJson(enabled);
        CheckJson(disabled);

        on.BucketBoundaries[0] = 0.03;
        Assert.Equal(0.02, off.BucketBoundaries[0]);
        var replacement = new OpenTelemetryOptions.HttpOptions().Histograms;
        double[] seconds = [0.15, 0.9];
        replacement.BucketBoundaries = seconds;
        enabled.Http.Histograms = replacement;
        Assert.Same(replacement, enabled.Http.Histograms);
        Assert.Same(seconds, enabled.Http.Histograms.BucketBoundaries);
        Assert.Same(off, disabled.Http.Histograms);
        traffic.AssertNoRequests();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Histogram_configuration_preserves_independent_data_filters(bool filterEf, bool filterRedis)
    {
        using var traffic = new HttpTelemetryTraffic();
        var builder = HttpTelemetryHost.Configured(histograms: false);
        builder.Configuration["OpenTelemetryOptions:Data:FilterEfStatements"] = filterEf.ToString();
        builder.Configuration["OpenTelemetryOptions:Data:FilterRedisCommands"] = filterRedis.ToString();
        var options = Bind(builder);
        Assert.Equal(filterEf, options.Data.FilterEfStatements);
        Assert.Equal(filterRedis, options.Data.FilterRedisCommands);
        Assert.False(options.Http.Histograms.Enabled);
        traffic.AssertNoRequests();
    }

    private static OpenTelemetryOptions Bind(HostApplicationBuilder builder)
    {
        Assert.Same(builder, builder.AddGhaylOpenTelemetry());
        using var host = builder.Build();
        return host.Services.GetRequiredService<IOptions<OpenTelemetryOptions>>().Value;
    }

    private static void CheckJson(OpenTelemetryOptions options)
    {
        var document = JsonSerializer.SerializeToElement(options);
        var http = Assert.Single(document.EnumerateObject(), field => field.NameEquals("Http"));
        var property = Assert.Single(http.Value.EnumerateObject());
        Assert.Equal("Histograms", property.Name);
        var original = options.Http.Histograms;
        Assert.Equal(original.Enabled, property.Value.GetProperty("Enabled").GetBoolean());
        var array = property.Value.GetProperty("BucketBoundaries");
        Assert.Equal(original.BucketBoundaries, array.Deserialize<double[]>());

        var copy = document.Deserialize<OpenTelemetryOptions>();
        Assert.NotNull(copy);
        Assert.NotSame(original, copy.Http.Histograms);
        Assert.Equal(original.Enabled, copy.Http.Histograms.Enabled);
        Assert.Equal(original.BucketBoundaries, copy.Http.Histograms.BucketBoundaries);
    }
}
