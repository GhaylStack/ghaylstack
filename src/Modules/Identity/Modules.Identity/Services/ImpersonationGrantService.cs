using System.Net;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Caching;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Services;

internal readonly record struct ImpersonationBinding(
    string ActorUserId, string ActorTenantId, string TargetUserId, string TargetTenantId)
{
    internal static ImpersonationBinding From(CreateGrantInput input) =>
        new(input.ActorUserId, input.ActorTenantId, input.ImpersonatedUserId, input.ImpersonatedTenantId);

    internal bool Matches(ImpersonationGrant grant) =>
        ActorUserId == grant.ActorUserId && ActorTenantId == grant.ActorTenantId
        && TargetUserId == grant.ImpersonatedUserId && TargetTenantId == grant.ImpersonatedTenantId;

    internal bool Matches(ImpersonationGrantDto grant) =>
        ActorUserId == grant.ActorUserId && ActorTenantId == grant.ActorTenantId
        && TargetUserId == grant.ImpersonatedUserId && TargetTenantId == grant.ImpersonatedTenantId;
}

// A status-only lookup cannot authorize a signed identity or prove which
// concurrent caller closed a grant. These checks belong at the storage boundary.
internal interface IImpersonationGrantAuthority
{
    Task<bool> IsUnavailableAsync(string jti, ImpersonationBinding expected, CancellationToken ct);
    Task<bool> TryEndActiveAsync(string jti, ImpersonationBinding expected, CancellationToken ct);
    Task<bool> CloseCreatedAsync(Guid id, string jti, ImpersonationBinding expected, CancellationToken ct);
}

internal sealed class ImpersonationGrantService : IImpersonationGrantService, IImpersonationGrantAuthority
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

    private static readonly Action<ILogger, Exception?> ReconciliationFailed =
        LoggerMessage.Define(LogLevel.Error, new EventId(3, "ImpersonationInsertCleanupFailed"),
            "The failed impersonation grant insert could not be reconciled.");

    private readonly IServiceProvider? _services;
    private readonly IdentityDbContext? _supplied;
    private readonly HybridCache _cache;
    private readonly TimeProvider _clock;

    // The DI path never resolves a business tenant's IdentityDbContext.
    public ImpersonationGrantService(IServiceProvider services, HybridCache cache, TimeProvider timeProvider)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _cache = cache;
        _clock = timeProvider;
    }

    // Explicit store callers own their context and any existing transaction.
    internal ImpersonationGrantService(IdentityDbContext db, HybridCache cache, TimeProvider timeProvider)
    {
        _supplied = db ?? throw new ArgumentNullException(nameof(db));
        _cache = cache;
        _clock = timeProvider;
    }

    private async Task<T> InStoreAsync<T>(Func<IdentityDbContext, Task<T>> operation, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_supplied is not null)
        {
            return await operation(_supplied).ConfigureAwait(false);
        }

        var services = _services!;
        var accessor = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        var original = accessor.MultiTenantContext;
        try
        {
            // Select shared Identity before even resolving DbContextOptions.
            // Dispose the scope before restoring the previous selection.
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(null);
            var scope = services.CreateAsyncScope();
            await using var lifetime = scope.ConfigureAwait(false);
            var provider = scope.ServiceProvider;
            if (provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>()
                    .MultiTenantContext.TenantInfo is not null)
            {
                throw new InvalidOperationException("Shared Identity store unavailable.");
            }

            return await operation(provider.GetRequiredService<IdentityDbContext>()).ConfigureAwait(false);
        }
        finally
        {
            setter.MultiTenantContext = original;
        }
    }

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

        bool attempted = false;
        try
        {
            bool committed = await InStoreAsync(async db =>
            {
                var entry = db.ImpersonationGrants.Add(grant);
                try
                {
                    attempted = true;
                    await SaveAsync(db, ct).ConfigureAwait(false);
                    return !HasTransaction(db);
                }
                catch
                {
                    entry.State = EntityState.Detached;
                    throw;
                }
            }, ct).ConfigureAwait(false);

            if (committed)
            {
                byte state = grant.ExpiresAtUtc <= UtcNow() ? Terminal : Active;
                await PublishAsync(grant.Jti, state, ct).ConfigureAwait(false);
            }

            ct.ThrowIfCancellationRequested();
            return Describe(grant, UtcNow());
        }
        catch when (attempted)
        {
            // Save or scope disposal can fail after a commit. A duplicate JTI
            // must never close an existing grant owned by a different insert.
            await ReconcileInsertAsync(grant.Id, input).ConfigureAwait(false);
            throw;
        }
    }

    private async Task ReconcileInsertAsync(Guid id, CreateGrantInput input)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            if (await CloseCreatedAsync(id, input.Jti, ImpersonationBinding.From(input), deadline.Token)
                .ConfigureAwait(false))
            {
                return;
            }
        }
        catch (Exception)
        {
            // An unavailable store cannot prove a terminal state.
        }

        try
        {
            if (_services?.GetService<ILogger<ImpersonationGrantService>>() is { } logger)
            {
                ReconciliationFailed(logger, null);
            }
        }
        catch (Exception)
        {
            // A disposed request scope or a failing sink must not mask the insert error.
        }
    }

    public async Task<ImpersonationGrantDto?> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        var grant = await InStoreAsync(db => db.ImpersonationGrants.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id, ct), ct).ConfigureAwait(false);
        return grant is null ? null : Describe(grant, UtcNow());
    }

    public Task<IReadOnlyList<ImpersonationGrantDto>> ListAsync(
        ImpersonationGrantStatus? status,
        string? impersonatedTenantId,
        string? actorUserId,
        int take,
        CancellationToken ct = default) =>
        InStoreAsync<IReadOnlyList<ImpersonationGrantDto>>(async db =>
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
        }, ct);

    public Task<ImpersonationGrantDto?> MarkEndedByJtiAsync(string jti, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jti);
        return TerminateAsync(new GrantKey(null, jti), End, ct);
    }

    public async Task<bool> TryEndActiveAsync(string jti, ImpersonationBinding expected, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jti);
        var key = new GrantKey(null, jti, expected, RequireActive: true);
        var closed = await TerminateAsync(key, End, ct).ConfigureAwait(false);
        if (closed is null)
        {
            return false;
        }

        // Confirm the committed result outside its transaction. Returning an
        // unchanged terminal DTO from an idempotent operation is insufficient.
        var confirmed = await GetByIdAsync(closed.Id, ct).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return confirmed is { EndedAtUtc: not null, RevokedAtUtc: null }
            && confirmed.Jti == jti && confirmed.ExpiresAtUtc > UtcNow() && expected.Matches(confirmed);
    }

    public async Task<bool> CloseCreatedAsync(Guid id, string jti, ImpersonationBinding expected, CancellationToken ct)
    {
        var key = new GrantKey(id, jti, expected);
        try
        {
            await TerminateAsync(key, End, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            ct.ThrowIfCancellationRequested();
            // Even a failed terminal cache publication may follow a durable
            // close. Trust only a fresh read of the exact inserted record.
        }

        var confirmed = await GetByIdAsync(id, ct).ConfigureAwait(false);
        return confirmed is not null && confirmed.Jti == jti && expected.Matches(confirmed)
            && (confirmed.EndedAtUtc.HasValue || confirmed.RevokedAtUtc.HasValue);
    }

    private static void End(ImpersonationGrant grant, DateTime now) => grant.MarkEnded(now);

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
            new GrantKey(id, null),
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

    Task<bool> IImpersonationGrantAuthority.IsUnavailableAsync(
        string jti, ImpersonationBinding expected, CancellationToken ct) =>
        IsUnavailableAsync(jti, expected, ct);

    private sealed record GrantSnapshot(string Jti, ImpersonationBinding Binding, bool Closed, DateTime ExpiresAtUtc);

    internal async Task<bool> IsUnavailableAsync(string jti, ImpersonationBinding? expected, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(jti))
        {
            return true;
        }

        bool queried = false;
        GrantSnapshot? snapshot = null;
        async ValueTask<byte> ReadAsync(CancellationToken token)
        {
            queried = true;
            snapshot = await InStoreAsync(db => db.ImpersonationGrants.AsNoTracking()
                .Where(grant => grant.Jti == jti)
                .Select(grant => new GrantSnapshot(
                    grant.Jti,
                    new ImpersonationBinding(grant.ActorUserId, grant.ActorTenantId,
                        grant.ImpersonatedUserId, grant.ImpersonatedTenantId),
                    grant.EndedAtUtc != null || grant.RevokedAtUtc != null,
                    grant.ExpiresAtUtc))
                .SingleOrDefaultAsync(token), token)
                .ConfigureAwait(false);
            if (snapshot is null || snapshot.Jti != jti)
            {
                return Unknown;
            }

            return snapshot.Closed || snapshot.ExpiresAtUtc <= UtcNow() ? Terminal : Active;
        }

        // Uncommitted observations must neither populate the shared cache nor
        // authorize an external credential.
        if (System.Transactions.Transaction.Current is not null || _supplied?.Database.CurrentTransaction is not null)
        {
            return expected.HasValue || await ReadAsync(ct).ConfigureAwait(false) != Active;
        }

        byte cached = await _cache.GetOrCreateAsync<byte>(
            CacheKeys.ImpersonationGrantStatus(jti), ReadAsync, Policy, cancellationToken: ct)
            .ConfigureAwait(false);
        // A stale miss can predate a committed insert or come from an older
        // tenant-selected reader. Only a signed binding warrants a fresh read.
        if (cached == Unknown && expected.HasValue && !queried)
        {
            cached = await ReadAsync(ct).ConfigureAwait(false);
            if (cached != Unknown)
            {
                await PublishAsync(jti, cached, ct).ConfigureAwait(false);
            }
        }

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
        return snapshot is null || snapshot.Jti != jti || snapshot.Closed || snapshot.ExpiresAtUtc <= UtcNow()
            || (expected.HasValue && snapshot.Binding != expected.Value);
    }

    private readonly record struct GrantKey(
        Guid? Id, string? Jti, ImpersonationBinding? Binding = null, bool RequireActive = false)
    {
        internal bool Matches(ImpersonationGrant grant) =>
            (!Id.HasValue || Id.Value == grant.Id)
            && (Jti is null || Jti == grant.Jti)
            && (!Binding.HasValue || Binding.Value.Matches(grant));
    }

    private readonly record struct Transition(ImpersonationGrant? Grant, bool Committed);

    private async Task<ImpersonationGrantDto?> TerminateAsync(
        GrantKey key, Action<ImpersonationGrant, DateTime> transition, CancellationToken ct)
    {
        var result = await InStoreAsync(async db =>
        {
            var database = db.Database;
            bool ownsCommit = database.IsRelational() && !HasTransaction(db);
            if (key.RequireActive && !ownsCommit)
            {
                return default(Transition);
            }

            async Task<Transition> ApplyAsync(CancellationToken token)
            {
                var grant = await SelectForTransition(db, key.Id, key.Jti).AsNoTracking()
                    .SingleOrDefaultAsync(token).ConfigureAwait(false);
                var now = UtcNow();
                if (grant is null || !key.Matches(grant)
                    || (key.RequireActive && (grant.IsTerminal || now >= grant.ExpiresAtUtc)))
                {
                    return default;
                }

                if (grant.IsTerminal)
                {
                    return new Transition(grant, false);
                }

                var tracked = TrackSnapshot(db, grant);
                try
                {
                    transition(tracked, now);
                    await SaveAsync(db, token).ConfigureAwait(false);
                    return new Transition(tracked, ownsCommit || !HasTransaction(db));
                }
                catch
                {
                    // A later, unrelated caller-owned save cannot retry this write.
                    db.Entry(tracked).State = EntityState.Detached;
                    throw;
                }
            }

            if (!ownsCommit)
            {
                return await ApplyAsync(ct).ConfigureAwait(false);
            }

            return await database.CreateExecutionStrategy().ExecuteAsync(async token =>
            {
                var transaction = await database.BeginTransactionAsync(token).ConfigureAwait(false);
                await using var lifetime = transaction.ConfigureAwait(false);
                var change = await ApplyAsync(token).ConfigureAwait(false);
                await transaction.CommitAsync(token).ConfigureAwait(false);
                return change;
            }, ct).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        if (result.Grant is null)
        {
            return null;
        }

        if (result.Committed)
        {
            await PublishAsync(result.Grant.Jti, Terminal, ct).ConfigureAwait(false);
        }

        return Describe(result.Grant, UtcNow());
    }

    private static bool HasTransaction(IdentityDbContext db) =>
        db.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null;

    private static async Task SaveAsync(IdentityDbContext db, CancellationToken ct)
    {
        if (await db.SaveChangesAsync(ct).ConfigureAwait(false) == 0)
        {
            throw new DbUpdateException("Impersonation grant write was not confirmed.");
        }
    }

    private static IQueryable<ImpersonationGrant> SelectForTransition(
        IdentityDbContext db, Guid? id, string? jti)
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

    private static ImpersonationGrant TrackSnapshot(IdentityDbContext db, ImpersonationGrant snapshot)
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
        _cache.SetAsync(CacheKeys.ImpersonationGrantStatus(jti), state, Policy, cancellationToken: ct);

    private DateTime UtcNow() => _clock.GetUtcNow().UtcDateTime;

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
