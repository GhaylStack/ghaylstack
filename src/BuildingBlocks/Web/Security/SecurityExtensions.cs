using Microsoft.AspNetCore.Builder;

namespace GhaylStack.Framework.Web.Security;

public static partial class SecurityExtensions
{
    public static IApplicationBuilder UseGhaylSecurityHeaders(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        return app.UseMiddleware<SecurityHeadersMiddleware>();
    }
}
