namespace GhaylStack.Framework.Web.Security;

/// <summary>Controls response security headers and additional content security policy sources.</summary>
public sealed class SecurityHeadersOptions
{
    public bool Enabled { get; set; } = true;

    public string[] ExcludedPaths { get; set; } = ["/scalar", "/openapi"];

    public bool AllowInlineStyles { get; set; } = true;

    public string[] ScriptSources { get; set; } = [];

    public string[] StyleSources { get; set; } = [];
}
