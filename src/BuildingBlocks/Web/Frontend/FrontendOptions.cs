namespace GhaylStack.Framework.Web.Frontend;

/// <summary>Specifies which frontend origins can be used to build user-facing links.</summary>
public sealed class FrontendOptions
{
    public string[] AllowedOrigins { get; init; } = [];

    /// <summary>Explicit destination for links generated without a browser origin.</summary>
    public string? DefaultOrigin { get; init; }
}
