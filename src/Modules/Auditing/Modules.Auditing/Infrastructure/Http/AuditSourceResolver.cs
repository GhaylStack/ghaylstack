using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Auditing;

internal static class AuditSourceResolver
{
    public static string Resolve(HttpContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        var source = "api";
        var segments = ctx.Request.Path.Value?.Trim('/').Split('/', 4);
        if (segments is [var prefix, { Length: > 0 } version, { Length: > 0 } module, ..]
            && prefix.Equals("api", StringComparison.OrdinalIgnoreCase)
            && version[0] is 'v' or 'V')
        {
            source += "." + module.ToLowerInvariant();
        }

        var name = ctx.GetEndpoint()?.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName;
        return string.IsNullOrWhiteSpace(name) ? source : $"{source}.{name}";
    }
}
