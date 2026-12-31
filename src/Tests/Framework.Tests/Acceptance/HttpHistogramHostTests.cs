using System.Collections.Concurrent;
using System.Diagnostics;
using GhaylStack.Framework.Caching;
using GhaylStack.Framework.Caching.Telemetry;
using GhaylStack.Framework.Web;
using GhaylStack.Framework.Web.Observability.OpenTelemetry;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Framework.Tests.Acceptance;

[Collection<HttpTelemetryScope>]
public sealed class HttpHistogramHostTests(ITestOutputHelper output)
{
    private const string HostingMeter = "Microsoft.AspNetCore.Hosting";
    private const string ServerDuration = "http.server.request.duration";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Platform_respects_the_host_registration_switch(bool enabled)
    {
        using var traffic = new HttpTelemetryTraffic();
        var builder = HttpTelemetryHost.Configured(histograms: true);
        using var configuration = builder.Configuration;
        Assert.Same(builder, builder.AddGhaylPlatform(options =>
        {
            options.EnableOpenTelemetry = enabled;
            options.EnableCors = false;
            options.EnableIdempotency = false;
            options.EnableOpenApi = false;
        }));

        if (enabled)
        {
            Assert.Single(builder.Services, d => d.ServiceType == typeof(MeterProvider));
            Assert.Single(builder.Services, d => d.ServiceType == typeof(ActivitySource));
        }
        else
        {
            Assert.DoesNotContain(builder.Services, d => d.ServiceType == typeof(MeterProvider));
            Assert.DoesNotContain(builder.Services, d => d.ServiceType == typeof(ActivitySource));
        }

        traffic.AssertNoRequests();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Memory_cache_exports_one_hit_one_miss_one_factory_and_one_removal(bool histograms)
    {
        using var traffic = new HttpTelemetryTraffic();
        using var capture = new HttpMetricCapture(CachingTelemetry.MeterName);
        using var reader = new BaseExportingMetricReader(capture);
        var builder = HttpTelemetryHost.Configured(histograms);
        builder.AddGhaylOpenTelemetry();
        builder.Services.AddGhaylCaching(builder.Configuration);
        builder.Services.AddOpenTelemetry().WithMetrics(metrics => metrics.AddReader(reader));
        using (var host = builder.Build())
        {
            var provider = host.Services.GetRequiredService<MeterProvider>();
            var cache = host.Services.GetRequiredService<HybridCache>();
            var key = $"histogram-test-{Guid.NewGuid():N}";
            var token = TestContext.Current.CancellationToken;
            Assert.Equal(37, await cache.GetOrCreateAsync(key, static _ => ValueTask.FromResult(37),
                cancellationToken: token));
            Assert.Equal(37, await cache.GetOrCreateAsync(key, static _ => ValueTask.FromResult(94),
                cancellationToken: token));
            await cache.RemoveAsync(key, token);

            Assert.True(provider.ForceFlush(10_000));
            Assert.Equal(["ghayl.cache.hits", "ghayl.cache.invalidations", "ghayl.cache.misses"],
                capture.Counters.Select(counter => counter.Instrument).Order(StringComparer.Ordinal));
            Assert.All(capture.Counters, counter => Assert.Equal(1L, counter.Value));
            var factory = Assert.Single(capture.Histograms);
            Assert.Equal("ghayl.cache.factory.duration", factory.Instrument);
            Assert.Equal("ms", factory.Unit);
            Assert.Equal(1L, factory.Count);
        }

        traffic.AssertNoRequests();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Hosting_reports_its_native_duration_and_exports_only_sanitized_non_health_spans(bool histograms)
    {
        using var traffic = new HttpTelemetryTraffic();
        using var server = new InProcessServer();
        using var metrics = new HttpMetricCapture(HostingMeter);
        using var reader = new BaseExportingMetricReader(metrics);
        using var spans = new ServerSpans();
        using var processor = new SimpleActivityExportProcessor(spans);
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection();
        HttpTelemetryHost.Configure(builder.Configuration, histograms);
        builder.Configuration["OpenTelemetryOptions:Tracing:Enabled"] = "true";
        builder.Services.AddSingleton<IServer>(server);
        builder.Services.AddLogging();
        builder.Services.AddRouting();
        builder.Services.AddMetrics();
        builder.AddGhaylOpenTelemetry();
        builder.Services.AddOpenTelemetry()
            .WithMetrics(m => m.AddReader(reader))
            .WithTracing(t => t.AddProcessor(processor));

        await using (var app = builder.Build())
        {
            const string route = "/reports/{id}";
            app.MapGet(route, NoContent);
            app.MapGet("/health/{**rest}", NoContent);
            app.MapGet("/alive/{**rest}", NoContent);
            app.MapGet("/healthier", NoContent);
            app.MapGet("/aliveagain", NoContent);
            var token = TestContext.Current.CancellationToken;
            var traces = app.Services.GetRequiredService<TracerProvider>();
            var provider = app.Services.GetRequiredService<MeterProvider>();
            await app.StartAsync(token);
            var source = app.Services.GetRequiredService<ActivitySource>();
            output.WriteLine($"Application source {source.Name}, listener present {source.HasListeners()}");
            using (var witness = source.StartActivity("test.tracing.ready"))
            {
                Assert.NotNull(witness);
            }

            foreach (var path in new[] { "/reports/private-id", "/health", "/HEALTH/ready",
                "/alive", "/alive/ping", "/healthier", "/aliveagain" })
            {
                await server.SendAsync(path, app.Services, token);
            }

            Assert.True(provider.ForceFlush(10_000));
            var observed = metrics.Histograms.Select(point => point.Instrument).Distinct().ToArray();
            output.WriteLine($"Hosting histograms on {HostingMeter}: {string.Join(", ", observed)}");
            Assert.Contains(ServerDuration, observed);
            Assert.DoesNotContain("http.server.duration", observed);
            var durations = metrics.Histograms.Where(point => point.Instrument == ServerDuration).ToArray();
            Assert.Equal(7L, durations.Sum(point => point.Count));
            Assert.All(durations, point =>
            {
                Assert.Equal("s", point.Unit);
                Assert.NotEqual(new[] { 0.02, 0.4, 1, double.PositiveInfinity }, point.Bounds);
            });

            Assert.True(traces.ForceFlush(10_000));
            foreach (var activity in spans.Finished)
            {
                output.WriteLine($"Exported {activity.Source.Name} / {activity.Kind} / {activity.OperationName}");
            }

            Assert.Single(spans.Finished, span => span.OperationName == "test.tracing.ready");
            // The host may use its application-specific ActivitySource. Identify
            // server requests by the hosting operation, independently of its source.
            var requests = spans.Finished.Where(span =>
                span.OperationName == "Microsoft.AspNetCore.Hosting.HttpRequestIn").ToArray();
            Assert.Equal([route, "/healthier", "/aliveagain"],
                requests.Select(span => span.GetTagItem("http.route") as string));
            Assert.All(requests, AssertRedacted);
            await app.StopAsync(token);
        }

        traffic.AssertNoRequests();
    }

    private static Task NoContent(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status204NoContent;
        return Task.CompletedTask;
    }

    private static void AssertRedacted(Activity span)
    {
        Assert.Equal(ActivityKind.Server, span.Kind);
        Assert.Equal("GET", span.GetTagItem("http.request.method"));
        Assert.Equal(204, span.GetTagItem("http.response.status_code"));
        Assert.Equal("[redacted]", span.GetTagItem("http.host"));
        Assert.Equal(span.GetTagItem("http.route"), span.GetTagItem("http.target"));
        Assert.Null(span.GetTagItem("url.query"));
        Assert.Null(span.GetTagItem("server.address"));
        Assert.DoesNotContain("private-", span.DisplayName, StringComparison.Ordinal);
        Assert.DoesNotContain(span.TagObjects,
            tag => tag.Value is string value && value.Contains("private-", StringComparison.Ordinal));
    }

    private sealed class ServerSpans : BaseExporter<Activity>
    {
        internal ConcurrentQueue<Activity> Finished { get; } = new();

        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var activity in batch)
            {
                Finished.Enqueue(activity);
            }

            return ExportResult.Success;
        }
    }

    // Dispatch through ASP.NET Core's actual hosting application and await
    // DisposeContext. A client's response can arrive before the measurements.
    private sealed class InProcessServer : IServer
    {
        private Func<IFeatureCollection, Task>? dispatch;
        public IFeatureCollection Features { get; } = new FeatureCollection();

        public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken)
            where TContext : notnull
        {
            dispatch = async features =>
            {
                var context = application.CreateContext(features);
                Exception? error = null;
                try
                {
                    await application.ProcessRequestAsync(context);
                }
                catch (Exception exception)
                {
                    error = exception;
                    throw;
                }
                finally
                {
                    application.DisposeContext(context, error);
                }
            };
            return Task.CompletedTask;
        }

        internal async Task SendAsync(string path, IServiceProvider services, CancellationToken token)
        {
            Assert.NotNull(dispatch);
            await using var scope = services.CreateAsyncScope();
            var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider, RequestAborted = token };
            context.Request.Method = HttpMethods.Get;
            context.Request.Scheme = "https";
            context.Request.Protocol = "HTTP/1.1";
            context.Request.Host = new HostString("private-host.example");
            context.Request.Path = path;
            context.Request.QueryString = new QueryString("?probe=private-query");
            context.Request.Headers.UserAgent = "private-agent";
            await dispatch(context.Features);
            Assert.Equal(StatusCodes.Status204NoContent, context.Response.StatusCode);
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            dispatch = null;
            return Task.CompletedTask;
        }

        public void Dispose() => dispatch = null;
    }
}
