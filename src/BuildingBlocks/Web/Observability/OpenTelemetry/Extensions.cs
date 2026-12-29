using System.Diagnostics;
using System.Globalization;
using GhaylStack.Framework.Caching.Telemetry;
using Mediator;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using StackExchange.Redis;

namespace GhaylStack.Framework.Web.Observability.OpenTelemetry;

public static partial class Extensions
{
    public static IHostApplicationBuilder AddGhaylOpenTelemetry(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var section = builder.Configuration.GetSection(OpenTelemetryOptions.SectionName);
        if (!section.GetValue("Enabled", true))
        {
            return builder;
        }

        var options = section.Get<OpenTelemetryOptions>() ?? new();
        var services = builder.Services;
        services.AddOptions<OpenTelemetryOptions>()
            .Bind(section)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var application = builder.Environment.ApplicationName;
        services.AddSingleton(_ => new ActivitySource(application));
        if (options.Mediator.Enabled)
        {
            services.TryAddEnumerable(ServiceDescriptor.Scoped(typeof(IPipelineBehavior<,>), typeof(MediatorTracingBehavior<,>)));
        }

        var destination = OtlpDestination.Resolve(builder.Configuration);
        var telemetry = services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(OtlpDestination.ServiceName(builder)));

        if (options.Tracing.Enabled)
        {
            services.AddHostedService(provider => new DataCommandTracing(
                provider.GetService<IConnectionMultiplexer>(),
                provider.GetRequiredService<IOptions<OpenTelemetryOptions>>().Value.Data));

            telemetry.WithTracing(tracing =>
            {
                tracing.AddSource(application, "Ghayl.Hangfire", CachingTelemetry.ActivitySourceName,
                        DataCommandTracing.EfSource, DataCommandTracing.RedisSource)
                    .AddNpgsql()
                    .AddAspNetCoreInstrumentation(http =>
                    {
                        http.Filter = static context =>
                            !context.Request.Path.StartsWithSegments("/health")
                            && !context.Request.Path.StartsWithSegments("/alive");
                        http.EnrichWithHttpRequest = HttpActivityPrivacy.ServerRequest;
                        http.EnrichWithHttpResponse = HttpActivityPrivacy.ServerResponse;
                    })
                    .AddHttpClientInstrumentation(http =>
                    {
                        http.EnrichWithHttpRequestMessage = HttpActivityPrivacy.ClientRequest;
                        http.EnrichWithHttpResponseMessage = HttpActivityPrivacy.ClientResponse;
                    })
                    .AddProcessor(new HttpActivityPrivacy());

                if (destination is not null)
                {
                    tracing.AddOtlpExporter(export => ConfigureExporter(export, destination, "traces"));
                }
            });
        }

        if (options.Metrics.Enabled)
        {
            var meters = options.Metrics.MeterNames ?? [];
            var boundaries = section.GetSection("Http:Histograms:BucketBoundaries").Get<double[]>();
            var interval = MetricInterval(builder.Configuration["OTEL_METRIC_EXPORT_INTERVAL"]);
            telemetry.WithMetrics(metrics =>
            {
                metrics.AddRuntimeInstrumentation()
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddNpgsqlInstrumentation()
                    .AddMeter(CachingTelemetry.MeterName, "GhaylStack.Modules.Auditing", "Ghayl.Eventing");

                foreach (var name in meters.Where(static value => !string.IsNullOrWhiteSpace(value)))
                {
                    metrics.AddMeter(name.Trim());
                }

                if (options.Http.Histograms.Enabled)
                {
                    metrics.AddView("http.server.duration", new ExplicitBucketHistogramConfiguration
                    {
                        Boundaries = boundaries is { Length: > 0 } ? boundaries : [0.01, 0.05, 0.1, 0.25, 0.5, 1, 2, 5]
                    });
                }

                if (destination is not null)
                {
                    metrics.AddOtlpExporter((export, reader) =>
                    {
                        ConfigureExporter(export, destination, "metrics");
                        reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = interval;
                    });
                }
            });
        }

        return builder;
    }

    internal static int MetricInterval(string? input) =>
        int.TryParse(input, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value
            : 10_000;

    private static void ConfigureExporter(OtlpExporterOptions exporter, OtlpDestination destination, string signal)
    {
        // The SDK handles signal-specific endpoints, protocols and headers for an environment override.
        if (!destination.FromEnvironment)
        {
            exporter.Protocol = destination.Http ? OtlpExportProtocol.HttpProtobuf : OtlpExportProtocol.Grpc;
            exporter.Endpoint = destination.ForSignal(signal);
        }
    }
}
