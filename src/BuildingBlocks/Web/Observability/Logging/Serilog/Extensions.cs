using System.Buffers;
using System.Collections.Immutable;
using GhaylStack.Framework.Web.Observability.OpenTelemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;
using Serilog.Filters;
using Serilog.Sinks.OpenTelemetry;

namespace GhaylStack.Framework.Web.Observability.Logging.Serilog;

/// <summary>Configures host logging and optional OTLP log export.</summary>
public static partial class Extensions
{
    private static readonly ImmutableArray<(string Category, LogEventLevel Minimum)> CategoryThresholds =
    [
        ("Finbuckle.MultiTenant", LogEventLevel.Warning),
        ("Hangfire", LogEventLevel.Warning),
        ("Microsoft", LogEventLevel.Warning),
        ("Microsoft.EntityFrameworkCore", LogEventLevel.Error),
        ("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
    ];

    private static readonly SearchValues<char> HeaderNameCharacters = SearchValues.Create(
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789!#$%&'*+-.^_`|~");

    /// <summary>Registers the host's Serilog pipeline and request context services.</summary>
    /// <param name="builder">The application builder being configured.</param>
    /// <returns>The supplied builder.</returns>
    /// <exception cref="ArgumentNullException">The builder is null.</exception>
    public static IHostApplicationBuilder AddGhaylLogging(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddHttpContextAccessor();
        builder.Services.TryAddSingleton<HttpRequestContextEnricher>();
        builder.Services.AddSerilog((services, logger) =>
        {
            logger.ReadFrom.Configuration(builder.Configuration);
            logger.ReadFrom.Services(services);

            foreach (var (category, minimum) in CategoryThresholds)
            {
                logger.MinimumLevel.Override(category, minimum);
            }

            var requestContext = services.GetRequiredService<HttpRequestContextEnricher>();
            logger.Enrich.FromLogContext()
                .Enrich.With(requestContext)
                .Enrich.With(new LogPrivacy());

            logger.Filter.ByExcluding(Matching.FromSource("Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware"))
                .Filter.ByExcluding(LogPrivacy.ContainsSensitiveText);

            ConfigureLogExport(builder, logger);
        });

        return builder;
    }

    private static void ConfigureLogExport(IHostApplicationBuilder builder, LoggerConfiguration logger)
    {
        if (OtlpDestination.Resolve(builder.Configuration) is not { } destination)
        {
            return;
        }

        logger.WriteTo.OpenTelemetry(options =>
        {
            // Leave the shared endpoint unset so only the logs signal has a target.
            options.Endpoint = null;
            options.LogsEndpoint = destination.ForSignal("logs").AbsoluteUri;
            options.Protocol = destination.Http ? OtlpProtocol.HttpProtobuf : OtlpProtocol.Grpc;
            options.ResourceAttributes = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["service.name"] = OtlpDestination.ServiceName(builder)
            };
            options.Headers = Headers(builder.Configuration["OTEL_EXPORTER_OTLP_HEADERS"]);
        }, ignoreEnvironment: true);
    }

    /// <summary>Parses printable OTLP header fields without decoding their values.</summary>
    internal static IDictionary<string, string> Headers(string? input)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var fields = input.AsSpan();
        foreach (var range in fields.Split(','))
        {
            var field = fields[range];
            var separator = field.IndexOf('=');
            // Check the entire original field, including whitespace around both parts.
            if (separator <= 0 || field.ContainsAnyExceptInRange(' ', '~'))
            {
                continue;
            }

            var name = field[..separator].Trim(' ');
            var value = field[(separator + 1)..].Trim(' ');
            if (!value.IsEmpty && CanForwardHeader(name))
            {
                headers[name.ToString()] = value.ToString();
            }
        }

        return headers;
    }

    private static bool CanForwardHeader(ReadOnlySpan<char> name) =>
        !name.IsEmpty &&
        !name.ContainsAnyExcept(HeaderNameCharacters) &&
        !name.Equals("Host", StringComparison.OrdinalIgnoreCase) &&
        !name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) &&
        !name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase);
}
