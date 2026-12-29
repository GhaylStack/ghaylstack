using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Framework.Web.Observability.OpenTelemetry;

internal sealed class OtlpDestination
{
    private readonly Uri endpoint;

    private OtlpDestination(Uri endpoint, string? protocol, bool fromEnvironment)
    {
        this.endpoint = endpoint;
        Http = string.Equals(protocol?.Trim(), "http/protobuf", StringComparison.OrdinalIgnoreCase);
        FromEnvironment = fromEnvironment;
    }

    internal bool Http { get; }
    internal bool FromEnvironment { get; }

    internal static string ServiceName(IHostApplicationBuilder builder) =>
        builder.Configuration["OTEL_SERVICE_NAME"]?.Trim() is { Length: > 0 } name
            ? name
            : builder.Environment.ApplicationName;

    internal static OtlpDestination? Resolve(IConfiguration configuration)
    {
        var telemetry = configuration.GetSection(OpenTelemetryOptions.SectionName);
        if (!telemetry.GetValue("Enabled", true))
        {
            return null;
        }

        var address = configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
        var environmental = !string.IsNullOrWhiteSpace(address);
        var protocol = configuration["OTEL_EXPORTER_OTLP_PROTOCOL"];
        if (!environmental)
        {
            var settings = telemetry.GetSection("Exporter:Otlp");
            address = settings["Endpoint"];
            if (!settings.GetValue<bool>("Enabled") || string.IsNullOrWhiteSpace(address))
            {
                return null;
            }

            protocol = settings["Protocol"];
        }

        if (!Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
        {
            throw new InvalidOperationException("OTLP requires an HTTP(S) endpoint without credentials, query or fragment.");
        }

        return new OtlpDestination(uri, protocol, environmental);
    }

    internal Uri ForSignal(string signal)
    {
        if (!Http)
        {
            return endpoint;
        }

        var root = endpoint.AbsoluteUri.TrimEnd('/');
        var suffix = "/v1/" + signal;
        return new Uri(root.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? root : root + suffix);
    }
}
