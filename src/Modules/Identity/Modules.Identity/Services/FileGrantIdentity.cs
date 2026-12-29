using System.Security.Claims;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Stores;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Modules.Identity.Services;

public static class FileGrantIdentityExtensions
{
    public static IServiceCollection AddFileGrantIdentity(
        this IServiceCollection services,
        Func<AppTenantInfo, DateTime, bool>? subscriptionPolicy = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddScoped<IFileGrantIdentity>(provider =>
            new FileGrantIdentity(provider, subscriptionPolicy));
    }
}

internal sealed class FileGrantIdentity(
    IServiceProvider services,
    Func<AppTenantInfo, DateTime, bool>? subscriptionPolicy) : IFileGrantIdentity
{
    private const string ViewTenants = "Permissions.Tenants.View";

    public async Task<ClaimsPrincipal?> ValidateAsync(FileGrantSubject subject, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (subject is null || !ValidBindings(subject))
        {
            return null;
        }

        try
        {
            var clock = services.GetRequiredService<TimeProvider>();
            var selected = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>()
                .MultiTenantContext.TenantInfo;
            if (clock.GetUtcNow() >= subject.ExpiresAt || selected is not { IsActive: true }
                || selected.Id != subject.TenantId)
            {
                return null;
            }

            bool authorized = await CheckStoresAsync(subject, selected, clock, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return authorized && clock.GetUtcNow() < subject.ExpiresAt ? Principal(subject) : null;
        }
        catch (Exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Never expose store, identity, session or permission details to a downloader.
            return null;
        }
    }

    private static bool ValidBindings(FileGrantSubject subject)
    {
        if (string.IsNullOrWhiteSpace(subject.TenantId) || string.IsNullOrWhiteSpace(subject.HomeTenantId)
            || !CanonicalId(subject.SubjectId)
            || (subject.HomeTenantId != subject.TenantId && subject.HomeTenantId != MultitenancyConstants.Root.Id))
        {
            return false;
        }

        if (subject is { ActorId: null, ActorTenantId: null, GrantId: null })
        {
            return subject.SessionId is null || CanonicalId(subject.SessionId);
        }

        return subject.SessionId is null
            && CanonicalId(subject.ActorId)
            && !string.IsNullOrWhiteSpace(subject.ActorTenantId)
            && !string.IsNullOrWhiteSpace(subject.GrantId)
            && (subject.ActorTenantId == subject.HomeTenantId
                ? subject.ActorId != subject.SubjectId
                : subject.ActorTenantId == MultitenancyConstants.Root.Id);
    }

    private static bool CanonicalId(string? value) =>
        Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty && id.ToString("D") == value;

    private async Task<bool> CheckStoresAsync(
        FileGrantSubject subject,
        AppTenantInfo selected,
        TimeProvider clock,
        CancellationToken ct)
    {
        var scope = services.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        // Finbuckle may register a distributed lookup cache ahead of the
        // catalog. A cached tenant must never authorize a new download.
        var catalogs = scope.ServiceProvider.GetServices<IMultiTenantStore<AppTenantInfo>>()
            .Where(store => store is not DistributedCacheStore<AppTenantInfo>)
            .Take(2)
            .ToArray();
        if (catalogs is not [var catalog])
        {
            return false;
        }

        var effective = await ResolveAsync(subject.TenantId).ConfigureAwait(false);
        if (effective is null || effective.ConnectionString != selected.ConnectionString)
        {
            return false;
        }

        bool isOverride = subject.HomeTenantId != subject.TenantId;
        var home = isOverride ? await ResolveAsync(subject.HomeTenantId).ConfigureAwait(false) : effective;
        if (home is null || !await InTenantAsync(home, CheckHomeAsync, ct).ConfigureAwait(false))
        {
            return false;
        }

        if (isOverride && !await CheckOperatorAsync(home, subject.SubjectId, ct).ConfigureAwait(false))
        {
            return false;
        }

        if (subject.ActorTenantId is null)
        {
            return true;
        }

        var actor = subject.ActorTenantId == home.Id ? home : await ResolveAsync(subject.ActorTenantId).ConfigureAwait(false);
        return actor is not null && await InTenantAsync(actor, CheckActorAsync, ct).ConfigureAwait(false);

        async Task<AppTenantInfo?> ResolveAsync(string id)
        {
            ct.ThrowIfCancellationRequested();
            var info = await catalog.GetAsync(id).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (info is not { IsActive: true } || info.Id != id)
            {
                return null;
            }

            var now = clock.GetUtcNow().UtcDateTime;
            bool valid = id == MultitenancyConstants.Root.Id
                || (subscriptionPolicy?.Invoke(info, now) ?? now <= info.ValidUpto);
            return valid ? info : null;
        }

        async Task<bool> CheckHomeAsync(IServiceProvider provider, CancellationToken token)
        {
            var db = provider.GetRequiredService<IdentityDbContext>();
            if (!await AccountAsync(db, subject.HomeTenantId, subject.SubjectId, clock, token).ConfigureAwait(false))
            {
                return false;
            }

            return subject.SessionId is null || await BoundSession.IsActiveAsync(
                provider, subject.HomeTenantId, subject.SubjectId, Guid.ParseExact(subject.SessionId, "D"), token)
                .ConfigureAwait(false);
        }

        async Task<bool> CheckActorAsync(IServiceProvider provider, CancellationToken token)
        {
            var db = provider.GetRequiredService<IdentityDbContext>();
            return await AccountAsync(db, subject.ActorTenantId, subject.ActorId!, clock, token).ConfigureAwait(false)
                && await MatchesGrantAsync(db, subject, clock, token).ConfigureAwait(false);
        }
    }

    private Task<bool> CheckOperatorAsync(AppTenantInfo home, string userId, CancellationToken ct)
    {
        // The permission service also supports request-driven home resolution.
        // Avoid importing an unrelated browser identity with a colliding user
        // ID. Only the verified home tenant is installed in the child scope.
        Task<bool> ReadAsync() => InTenantAsync(home, (provider, token) =>
            provider.GetRequiredService<IUserPermissionService>()
                .HasPermissionAsync(userId, ViewTenants, token), ct);

        if (ExecutionContext.IsFlowSuppressed())
        {
            return Task.Run(ReadAsync, ct);
        }

        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(ReadAsync, ct);
        }
    }

    private async Task<bool> InTenantAsync(
        AppTenantInfo tenant,
        Func<IServiceProvider, CancellationToken, Task<bool>> check,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var scope = services.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var provider = scope.ServiceProvider;
        var accessor = provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var setter = provider.GetRequiredService<IMultiTenantContextSetter>();
        var previous = accessor.MultiTenantContext;
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            return ReferenceEquals(accessor.MultiTenantContext.TenantInfo, tenant)
                && await check(provider, ct).ConfigureAwait(false);
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }

    private static async Task<bool> AccountAsync(
        IdentityDbContext db, string tenantId, string userId, TimeProvider clock, CancellationToken ct)
    {
        var account = await db.Users.AsNoTracking()
            .Where(user => user.Id == userId && EF.Property<string>(user, "TenantId") == tenantId)
            .Select(user => new
            {
                user.Id,
                Tenant = EF.Property<string>(user, "TenantId"),
                user.IsActive,
                user.EmailConfirmed,
                user.LockoutEnabled,
                user.LockoutEnd
            })
            .SingleOrDefaultAsync(ct)
            .ConfigureAwait(false);

        return account is { IsActive: true, EmailConfirmed: true }
            && account.Id == userId && account.Tenant == tenantId
            && (!account.LockoutEnabled || account.LockoutEnd is null || account.LockoutEnd <= clock.GetUtcNow());
    }

    private static async Task<bool> MatchesGrantAsync(
        IdentityDbContext db, FileGrantSubject subject, TimeProvider clock, CancellationToken ct)
    {
        // Global rows have no tenant filter. Read only from the actor's home
        // store and require every persisted binding, not just an existing JTI.
        var grant = await db.ImpersonationGrants.AsNoTracking()
            .Where(row => row.Jti == subject.GrantId)
            .Select(row => new
            {
                row.Jti,
                row.ActorUserId,
                row.ActorTenantId,
                row.ImpersonatedUserId,
                row.ImpersonatedTenantId,
                row.EndedAtUtc,
                row.RevokedAtUtc,
                row.ExpiresAtUtc
            })
            .SingleOrDefaultAsync(ct)
            .ConfigureAwait(false);

        return grant is { EndedAtUtc: null, RevokedAtUtc: null }
            && grant.Jti == subject.GrantId
            && grant.ActorUserId == subject.ActorId && grant.ActorTenantId == subject.ActorTenantId
            && grant.ImpersonatedUserId == subject.SubjectId && grant.ImpersonatedTenantId == subject.HomeTenantId
            && grant.ExpiresAtUtc > clock.GetUtcNow().UtcDateTime;
    }

    private static ClaimsPrincipal Principal(FileGrantSubject subject)
    {
        var identity = new ClaimsIdentity("FileGrant");
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, subject.SubjectId));
        identity.AddClaim(new Claim(ClaimConstants.Tenant, subject.HomeTenantId));
        if (subject.SessionId is not null)
        {
            identity.AddClaim(new Claim(ClaimConstants.SessionId, subject.SessionId));
        }
        else if (subject is { ActorId: not null, ActorTenantId: not null, GrantId: not null })
        {
            identity.AddClaim(new Claim(ClaimConstants.ActorSubject, subject.ActorId));
            identity.AddClaim(new Claim(ClaimConstants.ActorTenant, subject.ActorTenantId));
            identity.AddClaim(new Claim("jti", subject.GrantId));
        }

        return new ClaimsPrincipal(identity);
    }
}
