using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Services;

internal sealed class UserCountQuotaGaugeProvider(UserManager<GhaylUser> userManager) : IQuotaGaugeProvider
{
    private readonly UserManager<GhaylUser> _users = userManager ?? throw new ArgumentNullException(nameof(userManager));

    public QuotaResource Resource => QuotaResource.Users;

    public async ValueTask<long> GetCurrentAsync(string tenantId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ct.ThrowIfCancellationRequested();

        // The quota engine supplies the tenant being metered, even outside a request scope.
        return await _users.Users.IgnoreQueryFilters()
            .LongCountAsync(user => EF.Property<string>(user, "TenantId") == tenantId, ct)
            .ConfigureAwait(false);
    }
}
