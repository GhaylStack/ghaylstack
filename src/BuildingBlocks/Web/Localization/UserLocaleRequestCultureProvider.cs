using GhaylStack.Framework.Core.Localization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;

namespace GhaylStack.Framework.Web.Localization;

public sealed class UserLocaleRequestCultureProvider : RequestCultureProvider
{
    public override Task<ProviderCultureResult?> DetermineProviderCultureResult(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var tag = httpContext.User.FindFirst("locale")?.Value;
        return Task.FromResult(!string.IsNullOrWhiteSpace(tag) && SupportedCultures.Tags.Contains(tag, StringComparer.Ordinal)
            ? new ProviderCultureResult(tag)
            : null);
    }
}
