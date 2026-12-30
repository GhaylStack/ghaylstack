using System.Globalization;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Identity.Claims;
using GhaylStack.Framework.Shared.Multitenancy;
using Hangfire.Client;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Jobs;

public class GhaylJobFilter(IServiceProvider services) : IClientFilter
{
    private readonly IServiceProvider _services = services ?? throw new ArgumentNullException(nameof(services));

    public void OnCreating(CreatingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var request = _services.GetService<IHttpContextAccessor>()?.HttpContext;
        if (request is null)
        {
            // Non-HTTP producers supply their own explicit job context.
            return;
        }

        var provider = request.RequestServices ?? _services;
        var tenant = provider.GetService<IMultiTenantContextAccessor<AppTenantInfo>>()?.MultiTenantContext.TenantInfo;
        var principal = request.User;
        var authenticated = principal.Identity?.IsAuthenticated == true;
        var claimedTenant = authenticated ? principal.GetTenant() : null;
        if (!string.IsNullOrWhiteSpace(claimedTenant) &&
            !string.Equals(tenant?.Id, claimedTenant, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar"
                ? "تعذّر التحقق من مستأجر الطلب."
                : "The request tenant could not be verified.");
        }

        // Reserved keys always reflect this request. Never serialize the tenant object.
        context.Parameters.Remove("tenant");
        context.Parameters.Remove("userId");
        if (tenant is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(tenant.Id);
            context.SetJobParameter("tenant", tenant.Id);
        }

        var actor = authenticated ? principal.GetUserId() : null;
        if (!string.IsNullOrWhiteSpace(actor))
        {
            context.SetJobParameter("userId", actor);
        }
    }

    public void OnCreated(CreatedContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
    }
}
