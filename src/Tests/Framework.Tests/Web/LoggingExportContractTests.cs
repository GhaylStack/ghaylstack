using Framework.Tests.Acceptance;
using GhaylStack.Framework.Web.Observability.Logging.Serilog;
using GhaylStack.Framework.Web.Observability.OpenTelemetry;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Framework.Tests.Web;

[Collection<HttpTelemetryScope>]
public sealed class LoggingExportContractTests
{
    private const string Otlp = "OpenTelemetryOptions:Exporter:Otlp:";
    private const string Endpoint = "OTEL_EXPORTER_OTLP_ENDPOINT";
    private const string Protocol = "OTEL_EXPORTER_OTLP_PROTOCOL";
    private const string ServiceName = "OTEL_SERVICE_NAME";
    private const string Headers = "OTEL_EXPORTER_OTLP_HEADERS";
    private const string Collector = "https://127.0.0.1:0/collector";

    [Theory]
    [InlineData("false", "true", Collector, "invalid")]
    [InlineData("true", "false", "invalid", null)]
    [InlineData(null, null, Collector, null)]
    [InlineData("true", "true", null, null)]
    [InlineData(null, "true", "  ", "  ")]
    public void DisabledOrMissingDestinationSkipsExportSettings(
        string? enabled, string? exporterEnabled, string? sectionAddress, string? overrideAddress)
    {
        var builder = HttpTelemetryHost.Empty();
        using var configuration = builder.Configuration;
        configuration["OpenTelemetryOptions:Enabled"] = enabled;
        configuration[Otlp + "Enabled"] = exporterEnabled;
        configuration[Otlp + "Endpoint"] = sectionAddress;
        configuration[Endpoint] = overrideAddress;

        var inputs = InitializeLogging(builder);

        Assert.False(inputs.ServiceNameRead);
        Assert.Null(inputs.ConfiguredHeaders);
        Assert.Null(OtlpDestination.Resolve(configuration));
    }

    [Theory]
    [InlineData("relative", false)]
    [InlineData("file:///sample", false)]
    [InlineData("https://sample@127.0.0.1:0", true)]
    [InlineData(Collector + "?route=sample", true)]
    [InlineData(Collector + "#sample", false)]
    public void InvalidDestinationFailsDuringLoggerInitialization(string address, bool useOverride)
    {
        var builder = HttpTelemetryHost.Empty();
        using var configuration = builder.Configuration;
        configuration[Otlp + "Enabled"] = "true";
        configuration[Otlp + "Endpoint"] = useOverride ? Collector : address;
        configuration[Endpoint] = useOverride ? address : null;

        var error = Assert.Throws<InvalidOperationException>(() => InitializeLogging(builder));

        Assert.Contains("OTLP", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(address, error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, " HTTP/Protobuf ", true, "///", "/v1/logs", "  sample-worker  ", "sample-worker")]
    [InlineData(true, "http/protobuf", true, "/v1/logs/", "/v1/logs", "  ", null)]
    [InlineData(true, "grpc", false, "/", "/", "  sample-job ", "sample-job")]
    [InlineData(false, null, false, "", "", null, null)]
    public void OptInInitializesLoggingWithTheSelectedProtocolAndService(
        bool useOverride, string? protocol, bool http, string path, string expectedPath,
        string? service, string? expectedService)
    {
        var builder = HttpTelemetryHost.Empty();
        using var configuration = builder.Configuration;
        var address = "  " + Collector + path + "  ";
        configuration[Otlp + "Enabled"] = useOverride ? "false" : "true";
        configuration[Otlp + "Endpoint"] = useOverride ? "invalid" : address;
        configuration[Otlp + "Protocol"] = useOverride ? "http/protobuf" : protocol;
        configuration[Endpoint] = useOverride ? address : "  ";
        configuration[Protocol] = useOverride ? protocol : "grpc";
        configuration[ServiceName] = service;

        var inputs = InitializeLogging(builder);

        Assert.True(inputs.ServiceNameRead);
        Assert.Equal("x-route=sample", inputs.ConfiguredHeaders);
        var destination = OtlpDestination.Resolve(configuration);
        Assert.NotNull(destination);
        Assert.Equal(useOverride, destination.FromEnvironment);
        Assert.Equal(http, destination.Http);
        Assert.Equal(Collector + expectedPath, destination.ForSignal("logs").AbsoluteUri);
        Assert.Equal(expectedService ?? builder.Environment.ApplicationName, OtlpDestination.ServiceName(builder));
    }

    private static ExportInputs InitializeLogging(HostApplicationBuilder builder)
    {
        using var traffic = new HttpTelemetryTraffic();
        var inputs = new ExportInputs();
        builder.Configuration.Sources.Add(inputs);
        var previous = Log.Logger;
        using var isolated = new LoggerConfiguration().CreateLogger();
        try
        {
            Log.Logger = isolated;
            builder.AddGhaylLogging();
            // Resolve the real Serilog factory without starting a host or emitting a log.
            using var services = builder.Services.BuildServiceProvider();
            _ = services.GetRequiredService<ILoggerFactory>();
            return inputs;
        }
        finally
        {
            Log.Logger = previous;
            traffic.AssertNoRequests();
        }
    }

    // Observe only the inputs read by the exporter callback, without inspecting sink internals.
    private sealed class ExportInputs : ConfigurationProvider, IConfigurationSource
    {
        internal bool ServiceNameRead { get; private set; }
        internal string? ConfiguredHeaders { get; private set; }

        public IConfigurationProvider Build(IConfigurationBuilder builder) => this;

        public override bool TryGet(string key, out string? value)
        {
            if (key.Equals(Headers, StringComparison.OrdinalIgnoreCase))
            {
                value = "x-route=sample";
                ConfiguredHeaders = value;
                return true;
            }

            if (key.Equals(ServiceName, StringComparison.OrdinalIgnoreCase))
            {
                ServiceNameRead = true;
            }

            return base.TryGet(key, out value);
        }
    }
}
