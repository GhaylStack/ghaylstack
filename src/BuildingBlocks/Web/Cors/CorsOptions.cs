namespace GhaylStack.Framework.Web.Cors;

public sealed class CorsOptions
{
    // Registration supplies its own restricted starting values before binding.
    public CorsOptions()
    {
        const string wildcard = "*";
        AllowAll = true;
        AllowedOrigins = [];
        AllowedHeaders = [wildcard];
        AllowedMethods = [wildcard];
    }

    public bool AllowAll { get; init; }
    public string[] AllowedOrigins { get; init; }
    public string[] AllowedHeaders { get; init; }
    public string[] AllowedMethods { get; init; }
}
