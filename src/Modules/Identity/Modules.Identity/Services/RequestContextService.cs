using GhaylStack.Framework.Web.Origin;
using GhaylStack.Modules.Identity.Contracts.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace GhaylStack.Modules.Identity.Services;

internal sealed class RequestContextService : IRequestContextService
{
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IOptions<OriginOptions> _originOptions;

    public RequestContextService(IHttpContextAccessor httpContextAccessor, IOptions<OriginOptions> originOptions)
    {
        _httpContextAccessor = httpContextAccessor;
        _originOptions = originOptions;
    }

    public string? IpAddress => _httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent => ReadHeader(HeaderNames.UserAgent);

    // A caller-supplied label cannot establish the caller's identity or permissions.
    public string ClientId => ReadHeader("X-Client-Id") switch
    {
        string label when !label.AsSpan().IsWhiteSpace() => label,
        _ => "web"
    };

    public string? Origin => _originOptions.Value.OriginUrl is { IsAbsoluteUri: true } configured
        ? configured.AbsoluteUri.TrimEnd('/')
        : GetRequestOrigin(_httpContextAccessor.HttpContext?.Request);

    private string? ReadHeader(string name)
    {
        var headers = _httpContextAccessor.HttpContext?.Request.Headers;
        if (headers is null)
        {
            return null;
        }

        if (!headers.TryGetValue(name, out var values))
        {
            return string.Empty;
        }

        return values.Count switch
        {
            0 => string.Empty,
            1 => values[0] ?? string.Empty,
            _ => values.ToString()
        };
    }

    private static string? GetRequestOrigin(HttpRequest? request)
    {
        if (request is null)
        {
            return null;
        }

        var scheme = request.Scheme;
        var host = request.Host;
        if (string.IsNullOrWhiteSpace(scheme) || string.IsNullOrWhiteSpace(host.Value))
        {
            return null;
        }

        return $"{scheme}://{host.ToUriComponent()}{request.PathBase.ToUriComponent()}".TrimEnd('/');
    }
}
