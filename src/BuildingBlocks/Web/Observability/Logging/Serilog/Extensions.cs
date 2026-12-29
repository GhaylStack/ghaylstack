using GhaylStack.Framework.Web.Observability.OpenTelemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;
using Serilog.Filters;
using Serilog.Sinks.OpenTelemetry;

namespace GhaylStack.Framework.Web.Observability.Logging.Serilog;

public static partial class Extensions
{
    public static IHostApplicationBuilder AddGhaylLogging(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddHttpContextAccessor();
        builder.Services.TryAddSingleton<HttpRequestContextEnricher>();
        builder.Services.AddSerilog((services, logger) =>
        {
            logger.ReadFrom.Configuration(builder.Configuration)
                .ReadFrom.Services(services)
                .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
                .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Error)
                .MinimumLevel.Override("Hangfire", LogEventLevel.Warning)
                .MinimumLevel.Override("Finbuckle.MultiTenant", LogEventLevel.Warning)
                .Enrich.FromLogContext()
                .Enrich.With(services.GetRequiredService<HttpRequestContextEnricher>())
                .Enrich.With<LogPrivacy>()
                .Filter.ByExcluding(Matching.FromSource("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware"))
                .Filter.ByExcluding(LogPrivacy.ContainsSensitiveText);

            var destination = OtlpDestination.Resolve(builder.Configuration);
            if (destination is null)
            {
                return;
            }

            logger.WriteTo.OpenTelemetry(sink =>
            {
                sink.Protocol = destination.Http ? OtlpProtocol.HttpProtobuf : OtlpProtocol.Grpc;
                sink.Endpoint = null;
                sink.LogsEndpoint = destination.ForSignal("logs").AbsoluteUri;
                sink.ResourceAttributes = new Dictionary<string, object>
                {
                    ["service.name"] = OtlpDestination.ServiceName(builder)
                };
                sink.Headers = Headers(builder.Configuration["OTEL_EXPORTER_OTLP_HEADERS"]);
            }, ignoreEnvironment: true);
        });

        return builder;
    }

    internal static IDictionary<string, string> Headers(string? input)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in input?.Split(',') ?? [])
        {
            var equals = entry.IndexOf('=');
            if (equals < 1 || entry.Any(static c => c < ' ' || c > '~'))
            {
                continue;
            }

            var name = entry[..equals].Trim();
            var value = entry[(equals + 1)..].Trim();
            if (name.Length != 0 && value.Length != 0
                && name.All(static c => char.IsAsciiLetterOrDigit(c) || "!#$%&'*+-.^_`|~".Contains(c))
                && !name.Equals("Host", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                && !name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
            {
                result[name] = value;
            }
        }

        return result;
    }
}
