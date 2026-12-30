namespace GhaylStack.Framework.Web.Observability.OpenTelemetry;

/// <summary>Settings for host instrumentation. Binding these options performs no I/O.</summary>
public sealed class OpenTelemetryOptions
{
    public const string SectionName = nameof(OpenTelemetryOptions);

    public bool Enabled { get; set; } = true;
    public TracingOptions Tracing { get; set; } = new();
    public MetricsOptions Metrics { get; set; } = new();
    public ExporterOptions Exporter { get; set; } = new();
    public JobOptions Jobs { get; set; } = new();
    public MediatorOptions Mediator { get; set; } = new();
    public HttpOptions Http { get; set; } = new();
    public DataOptions Data { get; set; } = new();

    public sealed class TracingOptions
    {
        public bool Enabled { get; set; } = true;
    }

    public sealed class MetricsOptions
    {
        public bool Enabled { get; set; } = true;
        public string[]? MeterNames { get; set; }
    }

    public sealed class ExporterOptions
    {
        public OtlpOptions Otlp { get; set; } = new();
    }

    public sealed class OtlpOptions
    {
        public bool Enabled { get; set; } = true;
        public string? Endpoint { get; set; }
        public string? Protocol { get; set; }
    }

    public sealed class JobOptions
    {
        public bool Enabled { get; set; } = true;
    }

    public sealed class MediatorOptions
    {
        public bool Enabled { get; set; } = true;
    }

    public sealed class HttpOptions
    {
        public HistogramOptions Histograms { get; set; } = new();
    }

    public sealed class HistogramOptions
    {
        public bool Enabled { get; set; } = true;
        public double[]? BucketBoundaries { get; set; }
    }

    public sealed class DataOptions
    {
        public bool FilterEfStatements { get; set; } = true;
        public bool FilterRedisCommands { get; set; } = true;
    }
}
