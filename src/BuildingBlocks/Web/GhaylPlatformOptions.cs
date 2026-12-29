namespace GhaylStack.Framework.Web;

/// <summary>Selects services for this host before the container is built.</summary>
public sealed class GhaylPlatformOptions
{
    public bool EnableCors { get; set; } = true;
    public bool EnableOpenApi { get; set; } = true;
    public bool EnableOpenTelemetry { get; set; } = true;
    public bool EnableIdempotency { get; set; } = true;
    public bool EnableCaching { get; set; }
    public bool EnableJobs { get; set; }
    public bool EnableMailing { get; set; }
    public bool EnableFeatureFlags { get; set; }
    public bool EnableSse { get; set; }
    public bool EnableRealtime { get; set; }
    public bool EnableQuotas { get; set; }
}

/// <summary>Controls middleware and endpoint mapping for an HTTP host.</summary>
public sealed class GhaylPipelineOptions
{
    public bool UseCors { get; set; } = true;
    public bool UseOpenApi { get; set; } = true;
    public bool ServeStaticFiles { get; set; } = true;

    /// <summary>Install host-owned file access controls after HTTPS and CORS, before static delivery.</summary>
    public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder>? BeforeStaticFiles { get; set; }

    public bool MapModules { get; set; } = true;
    public bool MapSseEndpoints { get; set; }
    public bool MapRealtime { get; set; }
    public bool UseQuotas { get; set; }
}
