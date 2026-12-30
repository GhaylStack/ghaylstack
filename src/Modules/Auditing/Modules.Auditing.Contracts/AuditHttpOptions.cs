namespace GhaylStack.Modules.Auditing.Contracts;

/// <summary>
/// Limits for the HTTP capture layer. Endpoint exclusions and sensitive-content
/// policy still apply to every request and response in an allowed format.
/// </summary>
public sealed class AuditHttpOptions
{
    public bool CaptureBodies { get; set; } = true;

    public int MaxRequestBytes { get; set; } = 8 * 1024;

    public int MaxResponseBytes { get; set; } = 16 * 1024;

    public HashSet<string> AllowedContentTypes { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/json",
        "application/problem+json"
    };

    public HashSet<string> ExcludePathStartsWith { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        "/health", "/metrics", "/_framework", "/swagger", "/scalar", "/openapi"
    };

    public AuditSeverity MinExceptionSeverity { get; set; } = AuditSeverity.Error;
}
