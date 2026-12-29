using GhaylStack.Framework.Web.Origin;
using GhaylStack.Modules.Identity.Contracts.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Identity.Services;

internal sealed class RequestContextService(
    IHttpContextAccessor httpContextAccessor, IOptions<OriginOptions> originOptions) : IRequestContextService
{
    public string? IpAddress => httpContextAccessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    public string? UserAgent => httpContextAccessor.HttpContext?.Request.Headers.UserAgent.ToString();

    public string ClientId
    {
        get
        {
            var value = httpContextAccessor.HttpContext?.Request.Headers["X-Client-Id"].ToString();
            return string.IsNullOrWhiteSpace(value) ? "web" : value;
        }
    }

    public string? Origin
    {
        get
        {
            if (originOptions.Value.OriginUrl is { IsAbsoluteUri: true } configured)
            {
                return configured.AbsoluteUri.TrimEnd('/');
            }

            // Request metadata only. Security-sensitive links use the trusted frontend origin resolver.
            var request = httpContextAccessor.HttpContext?.Request;
            if (request is null || string.IsNullOrWhiteSpace(request.Scheme) ||
                !request.Host.HasValue || string.IsNullOrWhiteSpace(request.Host.Value))
            {
                return null;
            }

            return $"{request.Scheme}://{request.Host}{request.PathBase}".TrimEnd('/');
        }
    }
}
