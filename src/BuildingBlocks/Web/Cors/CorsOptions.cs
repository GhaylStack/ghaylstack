namespace GhaylStack.Framework.Web.Cors;

/// <summary>Describes the origins, headers and methods allowed for cross-origin browser requests.</summary>
public sealed class CorsOptions
{
    public bool AllowAll { get; init; } = true;

    public string[] AllowedOrigins { get; init; } = [];

    public string[] AllowedHeaders { get; init; } = ["*"];

    public string[] AllowedMethods { get; init; } = ["*"];
}
