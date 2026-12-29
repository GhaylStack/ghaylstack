using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Modules.Identity.Services;

internal static class BoundSession
{
    internal const string RefreshPrefix = "s1.";

    internal static string Fingerprint(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)).AsSpan(0, 8));

    internal static Claim[] Bind(IEnumerable<Claim> claims, Guid id) =>
        [
            .. claims.Where(c => !string.Equals(c.Type, ClaimConstants.SessionId, StringComparison.OrdinalIgnoreCase)),
            new(ClaimConstants.SessionId, id.ToString("D"))
        ];

    internal static async Task<TokenResponse> IssueAsync(IIdentityService identity, ITokenService tokens,
        ISessionService sessions, string subject, IEnumerable<Claim> claims, string? tenant, string ipAddress,
        string userAgent, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var authority = sessions as SessionService;
        var scope = authority?.RequireTenant(tenant, ct);
        var id = Guid.NewGuid();
        var issued = await tokens.IssueAsync(subject, Bind(claims, id), tenant, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (authority is not null)
        {
            await authority.StoreIssuedAsync(identity, subject, scope!, id, issued, ipAddress, userAgent, ct)
                .ConfigureAwait(false);
        }
        else
        {
            // Alternative implementations expose no shared transaction. Fail closed
            // and invalidate the newly created session if the second store fails.
            await sessions.CreateSessionAsync(id, subject, Fingerprint(issued.RefreshToken), ipAddress, userAgent,
                issued.RefreshTokenExpiresAt, ct).ConfigureAwait(false);
            try
            {
                ct.ThrowIfCancellationRequested();
                await identity.StoreRefreshTokenAsync(subject, issued.RefreshToken, issued.RefreshTokenExpiresAt, ct)
                    .ConfigureAwait(false);
            }
            catch
            {
                await sessions.RevokeSessionForAdminAsync(id, subject, "Issuance failed", CancellationToken.None)
                    .ConfigureAwait(false);
                throw;
            }
        }

        return issued;
    }

    internal static async Task<T> InTenantAsync<T>(IServiceProvider services, string tenantId,
        Func<IServiceProvider, Task<T>> action, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            throw SessionWriteScope.InvalidTenant();
        }

        await using var resolution = services.CreateAsyncScope();
        var provider = resolution.ServiceProvider;
        var store = provider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        var tenant = await store.GetAsync(tenantId).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        if (tenant is not { IsActive: true } || tenant.Id != tenantId)
        {
            throw SessionWriteScope.InvalidTenant();
        }

        var accessor = provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var setter = provider.GetRequiredService<IMultiTenantContextSetter>();
        var prior = accessor.MultiTenantContext;
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            await using var scope = services.CreateAsyncScope();
            var current = scope.ServiceProvider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
            if (current.MultiTenantContext.TenantInfo?.Id != tenantId)
            {
                throw SessionWriteScope.InvalidTenant();
            }

            ct.ThrowIfCancellationRequested();
            return await action(scope.ServiceProvider).ConfigureAwait(false);
        }
        finally
        {
            setter.MultiTenantContext = prior;
        }
    }

    internal static Task<bool> IsActiveAsync(
        IServiceProvider services, string tenantId, string subject, Guid id, CancellationToken ct) =>
        InTenantAsync(services, tenantId, async provider =>
        {
            var db = provider.GetRequiredService<IdentityDbContext>();
            var tenants = provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
            var scope = new SessionWriteScope(db, tenants);
            scope.RequireTenant(ct, tenantId);
            var now = provider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
            var active = await scope.Sessions(tenantId).AsNoTracking().AnyAsync(s =>
                s.Id == id && s.UserId == subject && !s.IsRevoked && s.ExpiresAt > now, ct).ConfigureAwait(false);
            scope.RequireTenant(ct, tenantId);
            return active;
        }, ct);
}
