namespace GhaylStack.Framework.Web.Observability.OpenTelemetry;

/// <summary>Configures telemetry collection, export and data filtering for the host.</summary>
public sealed class OpenTelemetryOptions
{
    /// <summary>The configuration section containing these settings.</summary>
    public const string SectionName = nameof(OpenTelemetryOptions);

    /// <summary>Enables telemetry globally. Defaults to true.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Controls trace collection.</summary>
    public TracingOptions Tracing { get; set; } = new();

    /// <summary>Controls metric collection and meter selection.</summary>
    public MetricsOptions Metrics { get; set; } = new();

    /// <summary>Configures telemetry export.</summary>
    public ExporterOptions Exporter { get; set; } = new();

    /// <summary>Controls job instrumentation.</summary>
    public JobOptions Jobs { get; set; } = new();

    /// <summary>Controls mediator instrumentation.</summary>
    public MediatorOptions Mediator { get; set; } = new();

    /// <summary>Configures HTTP instrumentation.</summary>
    public HttpOptions Http { get; set; } = new();

    /// <summary>Controls filtering of sensitive database statements and commands.</summary>
    public DataOptions Data { get; set; } = new();

    /// <summary>Settings for distributed tracing.</summary>
    public sealed class TracingOptions
    {
        /// <summary>Enables tracing when telemetry is active. Defaults to true.</summary>
        public bool Enabled { get; set; } = true;
    }

    /// <summary>Settings for collecting measurements from meters.</summary>
    public sealed class MetricsOptions
    {
        /// <summary>Enables metrics when telemetry is active. Defaults to true.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Optional meter names for the host to subscribe to. Defaults to null.</summary>
        public string[]? MeterNames { get; set; }
    }

    /// <summary>Settings for telemetry exporters.</summary>
    public sealed class ExporterOptions
    {
        /// <summary>Configures export over the OpenTelemetry Protocol.</summary>
        public OtlpOptions Otlp { get; set; } = new();
    }

    /// <summary>Settings for the OpenTelemetry Protocol (OTLP) exporter.</summary>
    public sealed class OtlpOptions
    {
        /// <summary>Enables OTLP export. Defaults to true.</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>Optional collector endpoint. Defaults to null.</summary>
        [System.ComponentModel.DataAnnotations.Url]
        public string? Endpoint { get; set; }

        /// <summary>Optional OTLP transport protocol. Defaults to null.</summary>
        public string? Protocol { get; set; }
    }

    /// <summary>Settings for job telemetry.</summary>
    public sealed class JobOptions
    {
        /// <summary>Enables job instrumentation. Defaults to true.</summary>
        public bool Enabled { get; set; } = true;
    }

    /// <summary>Settings for mediator telemetry.</summary>
    public sealed class MediatorOptions
    {
        /// <summary>Enables mediator instrumentation. Defaults to true.</summary>
        public bool Enabled { get; set; } = true;
    }

    /// <summary>Settings for HTTP telemetry.</summary>
    public sealed class HttpOptions
    {
        /// <summary>Configures the histogram view for HTTP request durations.</summary>
        public HistogramOptions Histograms { get; set; } = new();

        /// <summary>Settings for grouping HTTP request durations into buckets.</summary>
        public sealed class HistogramOptions
        {
            /// <summary>
            /// Enables the custom histogram view by default. When disabled, the underlying
            /// instrument can still emit measurements.
            /// </summary>
            public bool Enabled { get; set; } = true;

            /// <summary>
            /// Inclusive upper bounds in seconds. A null value (the default) or an empty
            /// array selects the host's default boundaries when the view is enabled.
            /// </summary>
            public double[]? BucketBoundaries { get; set; }
        }
    }

    /// <summary>Filters for raw database operations that may contain sensitive values.</summary>
    public sealed class DataOptions
    {
        /// <summary>Filters raw Entity Framework statements from telemetry by default.</summary>
        public bool FilterEfStatements { get; set; } = true;

        /// <summary>Filters raw Redis commands from telemetry by default.</summary>
        public bool FilterRedisCommands { get; set; } = true;
    }
}
