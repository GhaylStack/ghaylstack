using System.Net;
using GhaylStack.Framework.Caching;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace GhaylStack.Modules.Identity.Services;

internal readonly record struct ImpersonationBinding(
    string ActorUserId, string ActorTenantId, string TargetUserId, string TargetTenantId);

// Grants span the actor and target tenants. The endpoint authorizes visibility
// before selecting a grant or listing grants for a particular tenant.
internal sealed class ImpersonationGrantService(
    IdentityDbContext db,
    HybridCache cache,
    TimeProvider timeProvider) : IImpersonationGrantService
{
    private const byte Active = 0;
    private const byte Terminal = 1;
    private const byte Unknown = 2;
    private static readonly HybridCacheEntryOptions Policy = new()
    {
        Expiration = TimeSpan.FromMinutes(5),
        LocalCacheExpiration = TimeSpan.FromMinutes(1),
        Flags = HybridCacheEntryFlags.DisableCompression
    };

    public async Task<ImpersonationGrantDto> CreateAsync(CreateGrantInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        CheckReason(input.Reason);
        ct.ThrowIfCancellationRequested();
        var grant = ImpersonationGrant.Create(
            Guid.NewGuid(), input.Jti,
            input.ActorUserId, input.ActorUserName, input.ActorTenantId,
            input.ImpersonatedUserId, input.ImpersonatedUserName, input.ImpersonatedTenantId,
            input.Reason, input.StartedAtUtc, input.ExpiresAtUtc,
            input.ClientId, input.IpAddress, input.UserAgent);

        var entry = db.ImpersonationGrants.Add(grant);
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // Do not retry a rejected JTI on unrelated writes in this scope.
            entry.State = EntityState.Detached;
            throw;
        }

        byte state = grant.ExpiresAtUtc <= UtcNow() ? Terminal : Active;
        await PublishAsync(grant.Jti, state, ct).ConfigureAwait(false);
        return Describe(grant, UtcNow());
    }

    public async Task<ImpersonationGrantDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var grant = await db.ImpersonationGrants.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, ct)
            .ConfigureAwait(false);
        return grant is null ? null : Describe(grant, UtcNow());
    }

    public async Task<IReadOnlyList<ImpersonationGrantDto>> ListAsync(
        ImpersonationGrantStatus? status,
        string? impersonatedTenantId,
        string? actorUserId,
        int take,
        CancellationToken ct = default)
    {
        var now = UtcNow();
        var query = db.ImpersonationGrants.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(impersonatedTenantId))
        {
            query = query.Where(grant => grant.ImpersonatedTenantId == impersonatedTenantId);
        }

        if (!string.IsNullOrWhiteSpace(actorUserId))
        {
            query = query.Where(grant => grant.ActorUserId == actorUserId);
        }

        query = status switch
        {
            ImpersonationGrantStatus.Revoked => query.Where(grant => grant.RevokedAtUtc != null),
            ImpersonationGrantStatus.Ended => query.Where(grant => grant.EndedAtUtc != null),
            ImpersonationGrantStatus.Expired => Open(query).Where(grant => grant.ExpiresAtUtc <= now),
            ImpersonationGrantStatus.Active => Open(query).Where(grant => grant.ExpiresAtUtc > now),
            _ => query
        };

        var rows = await query.OrderByDescending(grant => grant.StartedAtUtc)
            .ThenBy(grant => grant.Id)
            .Take(Math.Clamp(take, 1, 500))
            .ToListAsync(ct)
            .ConfigureAwait(false);
        return rows.ConvertAll(grant => Describe(grant, now)).AsReadOnly();
    }

    public Task<ImpersonationGrantDto?> MarkEndedByJtiAsync(string jti, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jti);
        return TerminateAsync(null, jti, static (grant, now) => grant.MarkEnded(now), ct);
    }

    public async Task<ImpersonationGrantDto> RevokeAsync(
        Guid id,
        string revokedByUserId,
        string? revokedByUserName,
        string? reason,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(revokedByUserId);
        CheckReason(reason);
        var result = await TerminateAsync(
            id,
            null,
            (grant, now) => grant.Revoke(now, revokedByUserId, revokedByUserName, reason),
            ct).ConfigureAwait(false);
        return result ?? throw new NotFoundException("Identity.ImpersonationGrantNotFound")
            .Localized<IdentityResources>("Identity.ImpersonationGrantNotFound");
    }

    private static void CheckReason(string? reason)
    {
        if (reason is { Length: > 500 })
        {
            throw new CustomException("Validation.ReasonMaxLength", errors: null, statusCode: HttpStatusCode.BadRequest)
                .Localized<SharedResources>("Validation.ReasonMaxLength");
        }
    }

    public Task<bool> IsRevokedOrEndedAsync(string jti, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(jti) ? Task.FromResult(false) : IsUnavailableAsync(jti, null, ct);

    private sealed record GrantSnapshot(ImpersonationBinding Binding, bool Closed, DateTime ExpiresAtUtc);

    internal async Task<bool> IsUnavailableAsync(string jti, ImpersonationBinding? expected, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(jti))
        {
            return true;
        }

        GrantSnapshot? snapshot = null;
        async ValueTask<byte> ReadAsync(CancellationToken token)
        {
            snapshot = await db.ImpersonationGrants.AsNoTracking()
                .Where(grant => grant.Jti == jti)
                .Select(grant => new GrantSnapshot(
                    new ImpersonationBinding(grant.ActorUserId, grant.ActorTenantId,
                        grant.ImpersonatedUserId, grant.ImpersonatedTenantId),
                    grant.EndedAtUtc != null || grant.RevokedAtUtc != null,
                    grant.ExpiresAtUtc))
                .SingleOrDefaultAsync(token)
                .ConfigureAwait(false);
            if (snapshot is null)
            {
                return Unknown;
            }

            return snapshot.Closed || snapshot.ExpiresAtUtc <= UtcNow() ? Terminal : Active;
        }

        byte cached = await cache.GetOrCreateAsync<byte>(
            CacheKeys.ImpersonationGrantStatus(jti), ReadAsync, Policy, cancellationToken: ct)
            .ConfigureAwait(false);
        if (cached != Active)
        {
            return true;
        }

        // Use the cold read once. A local, distributed or coalesced positive
        // cannot replace a current database snapshot for this decision.
        if (snapshot is null)
        {
            byte current = await ReadAsync(ct).ConfigureAwait(false);
            if (current != Active)
            {
                await PublishAsync(jti, current, ct).ConfigureAwait(false);
                return true;
            }
        }

        // Recheck the clock after asynchronous cache work. A binding mismatch
        // denies this token only and must never poison the valid grant's key.
        ct.ThrowIfCancellationRequested();
        return snapshot is null || snapshot.Closed || snapshot.ExpiresAtUtc <= UtcNow()
            || (expected.HasValue && snapshot.Binding != expected.Value);
    }

    private async Task<ImpersonationGrantDto?> TerminateAsync(
        Guid? id,
        string? jti,
        Action<ImpersonationGrant, DateTime> transition,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        bool written = false;
        async Task<ImpersonationGrant?> ApplyAsync(CancellationToken token)
        {
            var grant = await SelectForTransition(id, jti).AsNoTracking()
                .SingleOrDefaultAsync(token).ConfigureAwait(false);
            if (grant is null || grant.IsTerminal)
            {
                return grant;
            }

            var tracked = TrackSnapshot(grant);
            transition(tracked, UtcNow());
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            written = true;
            return tracked;
        }

        var database = db.Database;
        ImpersonationGrant? persisted;
        if (database.IsRelational() && database.CurrentTransaction is null &&
            System.Transactions.Transaction.Current is null)
        {
            persisted = await database.CreateExecutionStrategy().ExecuteAsync(async token =>
            {
                var transaction = await database.BeginTransactionAsync(token).ConfigureAwait(false);
                await using var lifetime = transaction.ConfigureAwait(false);
                var result = await ApplyAsync(token).ConfigureAwait(false);
                await transaction.CommitAsync(token).ConfigureAwait(false);
                return result;
            }, ct).ConfigureAwait(false);
        }
        else
        {
            persisted = await ApplyAsync(ct).ConfigureAwait(false);
        }

        if (persisted is null)
        {
            return null;
        }

        if (written)
        {
            await PublishAsync(persisted.Jti, Terminal, ct).ConfigureAwait(false);
        }

        return Describe(persisted, UtcNow());
    }

    private IQueryable<ImpersonationGrant> SelectForTransition(Guid? id, string? jti)
    {
        var grants = db.ImpersonationGrants;
        if (db.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            // Both selectors lock the same global row through SaveChanges and
            // commit. The ID and JTI are parameters, never SQL fragments.
            return id is { } key
                ? grants.FromSql($"SELECT * FROM identity.\"ImpersonationGrants\" WHERE \"Id\" = {key} FOR UPDATE")
                : grants.FromSql($"SELECT * FROM identity.\"ImpersonationGrants\" WHERE \"Jti\" = {jti} FOR UPDATE");
        }

        return id.HasValue
            ? grants.Where(grant => grant.Id == id.Value)
            : grants.Where(grant => grant.Jti == jti);
    }

    private ImpersonationGrant TrackSnapshot(ImpersonationGrant snapshot)
    {
        // A create in this scope, or a retried transaction, may have left
        // another instance tracked. Start the domain change at the locked state.
        var local = db.ImpersonationGrants.Local.FindEntry(snapshot.Id);
        if (local is null)
        {
            return db.ImpersonationGrants.Attach(snapshot).Entity;
        }

        local.CurrentValues.SetValues(snapshot);
        local.OriginalValues.SetValues(snapshot);
        return local.Entity;
    }

    private ValueTask PublishAsync(string jti, byte state, CancellationToken ct) =>
        cache.SetAsync(CacheKeys.ImpersonationGrantStatus(jti), state, Policy, cancellationToken: ct);

    private DateTime UtcNow() => timeProvider.GetUtcNow().UtcDateTime;

    private static IQueryable<ImpersonationGrant> Open(IQueryable<ImpersonationGrant> grants) =>
        grants.Where(grant => grant.RevokedAtUtc == null && grant.EndedAtUtc == null);

    private static ImpersonationGrantDto Describe(ImpersonationGrant grant, DateTime now)
    {
        var status = grant switch
        {
            { RevokedAtUtc: not null } => ImpersonationGrantStatus.Revoked,
            { EndedAtUtc: not null } => ImpersonationGrantStatus.Ended,
            _ when grant.ExpiresAtUtc <= now => ImpersonationGrantStatus.Expired,
            _ => ImpersonationGrantStatus.Active
        };

        return new ImpersonationGrantDto(
            grant.Id, grant.Jti,
            grant.ActorUserId, grant.ActorUserName, grant.ActorTenantId,
            grant.ImpersonatedUserId, grant.ImpersonatedUserName, grant.ImpersonatedTenantId,
            grant.Reason, grant.StartedAtUtc, grant.ExpiresAtUtc,
            grant.EndedAtUtc, grant.RevokedAtUtc,
            grant.RevokedByUserId, grant.RevokedByUserName, grant.RevokeReason, status);
    }
}
