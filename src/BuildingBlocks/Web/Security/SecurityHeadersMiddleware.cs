using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace GhaylStack.Framework.Web.Security;

public sealed class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;
    private readonly SecurityHeadersOptions _settings;
    private readonly string _policy;

    public SecurityHeadersMiddleware(RequestDelegate next, IOptions<SecurityHeadersOptions> options)
    {
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(options);
        _next = next;
        _settings = options.Value;

        var inline = _settings.AllowInlineStyles ? " 'unsafe-inline'" : string.Empty;
        _policy = "default-src 'self'; img-src 'self' data: https:; "
            + $"script-src 'self' https:{Sources(_settings.ScriptSources)}; "
            + $"style-src 'self'{inline}{Sources(_settings.StyleSources)}; "
            + "object-src 'none'; frame-ancestors 'none'; base-uri 'self'";
    }

    public Task InvokeAsync(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (_settings.Enabled && _settings.ExcludedPaths?.Any(prefix =>
                !string.IsNullOrWhiteSpace(prefix) &&
                context.Request.Path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase)) != true)
        {
            var headers = context.Response.Headers;
            headers[HeaderNames.XContentTypeOptions] = "nosniff";
            headers[HeaderNames.XFrameOptions] = "DENY";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            headers["X-XSS-Protection"] = "0";
            headers.TryAdd(HeaderNames.ContentSecurityPolicy, _policy);
            if (context.Request.IsHttps)
            {
                headers[HeaderNames.StrictTransportSecurity] = "max-age=31536000; includeSubDomains";
            }
        }

        return _next(context);
    }

    private static string Sources(string[]? entries) =>
        entries is { Length: > 0 } ? " " + string.Join(' ', entries) : string.Empty;
}
