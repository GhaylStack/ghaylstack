using System.Net;
using System.Transactions;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Caching;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using IsolationLevel = System.Data.IsolationLevel;

namespace GhaylStack.Modules.Identity.Services;

internal readonly record struct ImpersonationBinding(
    string ActorUserId, string ActorTenantId, string TargetUserId, string TargetTenantId)
{
    internal static ImpersonationBinding From(CreateGrantInput input) =>
        new(input.ActorUserId, input.ActorTenantId, input.ImpersonatedUserId, input.ImpersonatedTenantId);

    internal bool Matches(ImpersonationGrant grant) =>
        ActorUserId == grant.ActorUserId && ActorTenantId == grant.ActorTenantId &&
        TargetUserId == grant.ImpersonatedUserId && TargetTenantId == grant.ImpersonatedTenantId;

    internal bool Matches(ImpersonationGrantDto grant) =>
        ActorUserId == grant.ActorUserId && ActorTenantId == grant.ActorTenantId &&
        TargetUserId == grant.ImpersonatedUserId && TargetTenantId == grant.ImpersonatedTenantId;
}

internal interface IImpersonationGrantAuthority
{
    Task<bool> IsUnavailableAsync(string jti, ImpersonationBinding expected, CancellationToken ct);
    Task<bool> TryEndActiveAsync(string jti, ImpersonationBinding expected, CancellationToken ct);
    Task<bool> CloseCreatedAsync(Guid id, string jti, ImpersonationBinding expected, CancellationToken ct);
}

internal sealed class ImpersonationGrantService : IImpersonationGrantService, IImpersonationGrantAuthority
{
    private const byte Available = 0;
    private const byte Terminal = 1;
    private const byte Unknown = 2;

    private static readonly HybridCacheEntryOptions StatusOptions = new()
    {
        Expiration = TimeSpan.FromMinutes(5),
        LocalCacheExpiration = TimeSpan.FromMinutes(1),
        Flags = HybridCacheEntryFlags.DisableCompression
    };

    private static readonly Action<ILogger, Exception?> InsertCleanupFailed = LoggerMessage.Define(
        LogLevel.Error, new EventId(3, "ImpersonationInsertCleanupFailed"),
        "Could not confirm closure of an impersonation grant after issuance failed.");

    private readonly IServiceProvider? _services;
    private readonly IdentityDbContext? _context;
    private readonly HybridCache _cache;
    private readonly TimeProvider _clock;

    public ImpersonationGrantService(IServiceProvider services, HybridCache cache, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
        _cache = cache;
        _clock = timeProvider;
    }

    internal ImpersonationGrantService(IdentityDbContext db, HybridCache cache, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(db);
        _context = db;
        _cache = cache;
        _clock = timeProvider;
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    private async Task<T> InStoreAsync<T>(
        Func<IdentityDbContext, CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        T result;
        if (_context is not null)
        {
            result = await operation(_context, ct);
        }
        else
        {
            var services = _services!;
            var accessor = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
            var setter = services.GetRequiredService<IMultiTenantContextSetter>();
            var previous = accessor.MultiTenantContext;
            try
            {
                setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(null);
                await using var scope = services.CreateAsyncScope();
                var shared = scope.ServiceProvider;
                if (shared.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>()
                    .MultiTenantContext.TenantInfo is not null)
                {
                    throw new InvalidOperationException("Shared Identity store unavailable.");
                }

                ct.ThrowIfCancellationRequested();
                result = await operation(shared.GetRequiredService<IdentityDbContext>(), ct);
            }
            finally
            {
                setter.MultiTenantContext = previous;
            }
        }

        ct.ThrowIfCancellationRequested();
        return result;
    }

    private static bool HasOwnerTransaction(IdentityDbContext db) =>
        System.Transactions.Transaction.Current is not null ||
        db.Database.CurrentTransaction is not null ||
        (db.Database.IsRelational() && db.Database.GetEnlistedTransaction() is not null);

    public async Task<ImpersonationGrantDto> CreateAsync(CreateGrantInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentException.ThrowIfNullOrWhiteSpace(input.Jti);
        ValidateReason(input.Reason);
        ct.ThrowIfCancellationRequested();
        var id = Guid.NewGuid();
        var binding = ImpersonationBinding.From(input);
        var grant = ImpersonationGrant.Create(
            id, input.Jti, input.ActorUserId, input.ActorUserName, input.ActorTenantId,
            input.ImpersonatedUserId, input.ImpersonatedUserName, input.ImpersonatedTenantId,
            input.Reason, input.StartedAtUtc, input.ExpiresAtUtc, input.ClientId, input.IpAddress, input.UserAgent);

        var attempted = false;
        try
        {
            var publish = await InStoreAsync(async (db, token) =>
            {
                var independent = !HasOwnerTransaction(db);
                try
                {
                    token.ThrowIfCancellationRequested();
                    db.Set<ImpersonationGrant>().Add(grant);
                    token.ThrowIfCancellationRequested();
                    attempted = true;
                    await SaveCheckedAsync(db, token);
                    return independent;
                }
                catch
                {
                    db.Entry(grant).State = EntityState.Detached;
                    throw;
                }
            }, ct);

            if (publish)
            {
                await PublishAsync(input.Jti, grant, ct);
            }

            ct.ThrowIfCancellationRequested();
            return Describe(grant, Now);
        }
        catch
        {
            if (attempted)
            {
                await ReconcileInsertAsync(id, input.Jti, binding);
            }

            throw;
        }
    }

    private async Task ReconcileInsertAsync(Guid id, string jti, ImpersonationBinding binding)
    {
        try
        {
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5), _clock);
            if (await CloseCreatedAsync(id, jti, binding, deadline.Token))
            {
                return;
            }
        }
        catch (Exception)
        {
            // An uncertain outcome must leave the original issuance error intact.
        }

        try
        {
            var logger = _services?.GetService<ILogger<ImpersonationGrantService>>() ??
                _context?.GetService<ILogger<ImpersonationGrantService>>();
            if (logger is not null)
            {
                InsertCleanupFailed(logger, null);
            }
        }
        catch (Exception)
        {
            // Neither service resolution nor a failing log sink owns the original failure.
        }
    }

    private static void ValidateReason(string? reason)
    {
        if (reason is { Length: > 500 })
        {
            throw new CustomException("Validation.ReasonMaxLength", errors: null, statusCode: HttpStatusCode.BadRequest)
                .Localized<SharedResources>("Validation.ReasonMaxLength");
        }
    }

    public Task<ImpersonationGrantDto?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        InStoreAsync((db, token) => Display(db.Set<ImpersonationGrant>().AsNoTracking()
            .Where(grant => grant.Id == id), Now).SingleOrDefaultAsync(token), ct);

    public Task<IReadOnlyList<ImpersonationGrantDto>> ListAsync(
        ImpersonationGrantStatus? status,
        string? impersonatedTenantId,
        string? actorUserId,
        int take,
        CancellationToken ct = default) =>
        InStoreAsync<IReadOnlyList<ImpersonationGrantDto>>(async (db, token) =>
        {
            var now = Now;
            var query = SelectByParties(db, impersonatedTenantId, actorUserId);
            query = status switch
            {
                ImpersonationGrantStatus.Revoked => query.Where(g => g.RevokedAtUtc != null),
                ImpersonationGrantStatus.Ended => query.Where(g =>
                    g.RevokedAtUtc == null && g.EndedAtUtc != null),
                ImpersonationGrantStatus.Active => query.Where(g =>
                    g.RevokedAtUtc == null && g.EndedAtUtc == null && g.ExpiresAtUtc > now),
                ImpersonationGrantStatus.Expired => query.Where(g =>
                    g.RevokedAtUtc == null && g.EndedAtUtc == null && g.ExpiresAtUtc <= now),
                _ => query
            };
            var page = query.OrderByDescending(g => g.StartedAtUtc).ThenBy(g => g.Id)
                .Take(Math.Clamp(take, 1, 500));
            return (await Display(page, now).ToListAsync(token)).AsReadOnly();
        }, ct);

    private static IQueryable<ImpersonationGrant> SelectByParties(
        IdentityDbContext db, string? targetTenant, string? actor)
    {
        var grants = db.Set<ImpersonationGrant>().AsNoTracking();
        var hasTenant = !string.IsNullOrWhiteSpace(targetTenant);
        var hasActor = !string.IsNullOrWhiteSpace(actor);

        return (hasTenant, hasActor) switch
        {
            (true, true) => grants.Where(g => g.ImpersonatedTenantId == targetTenant && g.ActorUserId == actor),
            (true, false) => grants.Where(g => g.ImpersonatedTenantId == targetTenant),
            (false, true) => grants.Where(g => g.ActorUserId == actor),
            (false, false) => grants
        };
    }

    private static IQueryable<ImpersonationGrantDto> Display(IQueryable<ImpersonationGrant> rows, DateTime now) =>
        from g in rows
        let timeStatus = g.ExpiresAtUtc <= now ? ImpersonationGrantStatus.Expired : ImpersonationGrantStatus.Active
        let endStatus = g.EndedAtUtc != null ? ImpersonationGrantStatus.Ended : timeStatus
        select new ImpersonationGrantDto(
            g.Id, g.Jti, g.ActorUserId, g.ActorUserName, g.ActorTenantId,
            g.ImpersonatedUserId, g.ImpersonatedUserName, g.ImpersonatedTenantId, g.Reason,
            g.StartedAtUtc, g.ExpiresAtUtc, g.EndedAtUtc, g.RevokedAtUtc,
            g.RevokedByUserId, g.RevokedByUserName, g.RevokeReason,
            g.RevokedAtUtc != null ? ImpersonationGrantStatus.Revoked : endStatus);

    private static ImpersonationGrantStatus Evaluate(ImpersonationGrant row, DateTime now) => row switch
    {
        { RevokedAtUtc: not null } => ImpersonationGrantStatus.Revoked,
        { EndedAtUtc: not null } => ImpersonationGrantStatus.Ended,
        _ when row.ExpiresAtUtc <= now => ImpersonationGrantStatus.Expired,
        _ => ImpersonationGrantStatus.Active
    };

    private static ImpersonationGrantDto Describe(ImpersonationGrant row, DateTime now) =>
        new(row.Id, row.Jti, row.ActorUserId, row.ActorUserName, row.ActorTenantId,
            row.ImpersonatedUserId, row.ImpersonatedUserName, row.ImpersonatedTenantId,
            row.Reason, row.StartedAtUtc, row.ExpiresAtUtc, row.EndedAtUtc, row.RevokedAtUtc,
            row.RevokedByUserId, row.RevokedByUserName, row.RevokeReason, Evaluate(row, now));

    private readonly record struct Revocation(string UserId, string? UserName, string? Reason);

    private readonly record struct Closure(
        Guid? Id,
        string? Jti,
        ImpersonationBinding? Binding = null,
        Revocation? Revoker = null,
        bool ActiveOnly = false)
    {
        public bool Selects(ImpersonationGrant row) =>
            (Id is null || Id == row.Id) && (Jti is null || Jti == row.Jti) &&
            (Binding is null || Binding.Value.Matches(row));
    }

    private readonly record struct Outcome(ImpersonationGrant? Row, bool Changed = false, bool Publish = false);

    public async Task<ImpersonationGrantDto?> MarkEndedByJtiAsync(string jti, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jti);
        var result = await TransitionAsync(new Closure(null, jti), ct);
        return result.Row is null ? null : Describe(result.Row, Now);
    }

    public async Task<ImpersonationGrantDto> RevokeAsync(
        Guid id, string revokedByUserId, string? revokedByUserName, string? reason,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(revokedByUserId);
        ValidateReason(reason);
        var actor = new Revocation(revokedByUserId, revokedByUserName, reason);
        var result = await TransitionAsync(new Closure(id, null, Revoker: actor), ct);
        return result.Row is null
            ? throw new NotFoundException("Impersonation grant not found.")
                .Localized<IdentityResources>("Identity.ImpersonationGrantNotFound")
            : Describe(result.Row, Now);
    }

    public async Task<bool> TryEndActiveAsync(string jti, ImpersonationBinding expected, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(jti))
        {
            return false;
        }

        var attempt = new Closure(null, jti, expected, ActiveOnly: true);
        var result = await TransitionAsync(attempt, ct);
        if (!result.Changed || result.Row is null)
        {
            return false;
        }

        var confirmed = await ReadCommittedAsync(result.Row.Id, ct);
        return confirmed is { EndedAtUtc: not null, RevokedAtUtc: null } &&
            confirmed.Id == result.Row.Id && attempt.Selects(confirmed) && confirmed.ExpiresAtUtc > Now;
    }

    public async Task<bool> CloseCreatedAsync(
        Guid id, string jti, ImpersonationBinding expected, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(jti))
        {
            return false;
        }

        var attempt = new Closure(id, jti, expected);
        try
        {
            await TransitionAsync(attempt, ct);
        }
        catch (Exception)
        {
            ct.ThrowIfCancellationRequested();
            // Commit, disposal and cache errors can all follow a durable transition.
        }

        var confirmed = await ReadCommittedAsync(id, ct);
        return confirmed is not null && attempt.Selects(confirmed) &&
            (confirmed.EndedAtUtc is not null || confirmed.RevokedAtUtc is not null);
    }

    private Task<ImpersonationGrant?> ReadCommittedAsync(Guid id, CancellationToken ct) =>
        InStoreAsync((db, token) => HasOwnerTransaction(db)
            ? Task.FromResult<ImpersonationGrant?>(null)
            : db.Set<ImpersonationGrant>().AsNoTracking().SingleOrDefaultAsync(g => g.Id == id, token), ct);

    private async Task<Outcome> TransitionAsync(Closure request, CancellationToken ct)
    {
        var result = await InStoreAsync((db, token) =>
        {
            var standalone = !HasOwnerTransaction(db);
            var ownTransaction = standalone && db.Database.IsRelational();
            if (request.ActiveOnly && !ownTransaction)
            {
                return Task.FromResult(default(Outcome));
            }

            Task<Outcome> Attempt(CancellationToken cancellation) =>
                ApplyAsync(db, request, standalone, ownTransaction, cancellation);

            return ownTransaction
                ? db.Database.CreateExecutionStrategy().ExecuteAsync(Attempt, token)
                : Attempt(token);
        }, ct);

        if (result is { Publish: true, Row: { } row })
        {
            await PublishAsync(row.Jti, row, ct);
        }

        ct.ThrowIfCancellationRequested();
        return result;
    }

    private async Task<Outcome> ApplyAsync(
        IdentityDbContext db, Closure request, bool standalone, bool ownTransaction, CancellationToken ct)
    {
        ImpersonationGrant? pending = null;
        try
        {
            var isolation = db.Database.IsNpgsql() ? IsolationLevel.ReadCommitted : IsolationLevel.Serializable;
            await using var transaction = ownTransaction
                ? await db.Database.BeginTransactionAsync(isolation, ct)
                : null;

            var locked = await ReadForUpdateAsync(db, request, ct);
            ct.ThrowIfCancellationRequested();
            if (locked is null || !request.Selects(locked))
            {
                return default;
            }

            var now = Now;
            if (locked.RevokedAtUtc is not null || locked.EndedAtUtc is not null ||
                (request.ActiveOnly && locked.ExpiresAtUtc <= now))
            {
                return new Outcome(locked);
            }

            pending = TrackSnapshot(db, locked);
            if (request.Revoker is { } actor)
            {
                pending.Revoke(now, actor.UserId, actor.UserName, actor.Reason);
            }
            else
            {
                pending.MarkEnded(now);
            }

            await SaveCheckedAsync(db, ct);
            ct.ThrowIfCancellationRequested();
            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }

            return new Outcome(pending, Changed: true, Publish: standalone);
        }
        catch
        {
            if (pending is not null)
            {
                db.Entry(pending).State = EntityState.Detached;
            }

            throw;
        }
    }

    private static Task<ImpersonationGrant?> ReadForUpdateAsync(
        IdentityDbContext db, Closure request, CancellationToken ct)
    {
        var grants = db.Set<ImpersonationGrant>();
        if (!db.Database.IsNpgsql())
        {
            return request.Id is Guid id
                ? grants.AsNoTracking().SingleOrDefaultAsync(g => g.Id == id, ct)
                : grants.AsNoTracking().SingleOrDefaultAsync(g => g.Jti == request.Jti, ct);
        }

        // Both selectors lock the same mapped row. FromSql binds the value as a database parameter.
        var locked = request.Id is Guid key
            ? grants.FromSql($"""SELECT * FROM "identity"."ImpersonationGrants" WHERE "Id" = {key} FOR UPDATE""")
            : grants.FromSql($"""SELECT * FROM "identity"."ImpersonationGrants" WHERE "Jti" = {request.Jti} FOR UPDATE""");
        return locked.AsNoTracking().SingleOrDefaultAsync(ct);
    }

    private static ImpersonationGrant TrackSnapshot(IdentityDbContext db, ImpersonationGrant snapshot)
    {
        var entry = db.ChangeTracker.Entries<ImpersonationGrant>()
            .SingleOrDefault(e => e.Entity.Id == snapshot.Id);
        if (entry is null)
        {
            return db.Attach(snapshot).Entity;
        }

        entry.CurrentValues.SetValues(snapshot);
        entry.OriginalValues.SetValues(snapshot);
        entry.State = EntityState.Unchanged;
        return entry.Entity;
    }

    private static async Task SaveCheckedAsync(IdentityDbContext db, CancellationToken ct)
    {
        if (await db.SaveChangesAsync(ct) == 0)
        {
            throw new DbUpdateException("The impersonation grant change was not persisted.");
        }
    }

    public Task<bool> IsRevokedOrEndedAsync(string jti, CancellationToken ct = default) =>
        string.IsNullOrWhiteSpace(jti) ? Task.FromResult(false) : IsUnavailableAsync(jti, null, ct);

    public Task<bool> IsUnavailableAsync(string jti, ImpersonationBinding expected, CancellationToken ct) =>
        IsUnavailableAsync(jti, (ImpersonationBinding?)expected, ct);

    internal async Task<bool> IsUnavailableAsync(
        string jti, ImpersonationBinding? expected, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(jti))
        {
            return true;
        }

        if (System.Transactions.Transaction.Current is not null ||
            (_context is not null && HasOwnerTransaction(_context)))
        {
            if (expected.HasValue)
            {
                return true;
            }

            var local = await InStoreAsync((db, token) => ReadExactAsync(db, jti, token), ct);
            return Classify(local) != Available;
        }

        // The cache factory owns its read scope. Coalesced work can outlive the first waiter.
        // Only the waiter whose factory ran has a local database observation.
        ImpersonationGrant? observed = null;
        var fetched = false;
        async ValueTask<byte> LoadAsync(CancellationToken cacheToken)
        {
            observed = await ReadStandaloneAsync(jti, cacheToken);
            cacheToken.ThrowIfCancellationRequested();
            fetched = true;
            return Classify(observed);
        }

        var hint = await _cache.GetOrCreateAsync<byte>(
            CacheKeys.ImpersonationGrantStatus(jti), LoadAsync, StatusOptions, cancellationToken: ct);
        ct.ThrowIfCancellationRequested();
        if (hint != Available && !(hint == Unknown && expected.HasValue))
        {
            return true;
        }

        if (!fetched)
        {
            observed = await ReadStandaloneAsync(jti, ct);
        }

        ct.ThrowIfCancellationRequested();
        if (hint != Classify(observed))
        {
            // Publish the state of the grant independently of the presented binding.
            await PublishAsync(jti, observed, ct);
        }

        return observed is null || observed.Jti != jti || (expected.HasValue && !expected.Value.Matches(observed)) ||
            Evaluate(observed, Now) != ImpersonationGrantStatus.Active;
    }

    private Task<ImpersonationGrant?> ReadStandaloneAsync(string jti, CancellationToken ct) =>
        InStoreAsync((db, token) => HasOwnerTransaction(db)
            ? throw new InvalidOperationException("Shared Identity store unavailable.")
            : ReadExactAsync(db, jti, token), ct);

    private static async Task<ImpersonationGrant?> ReadExactAsync(
        IdentityDbContext db, string jti, CancellationToken ct)
    {
        var row = await db.Set<ImpersonationGrant>().AsNoTracking().SingleOrDefaultAsync(g => g.Jti == jti, ct);
        return row?.Jti == jti ? row : null;
    }

    private byte Classify(ImpersonationGrant? row)
    {
        if (row is null)
        {
            return Unknown;
        }

        return Evaluate(row, Now) == ImpersonationGrantStatus.Active ? Available : Terminal;
    }

    private async Task PublishAsync(string jti, ImpersonationGrant? row, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var key = CacheKeys.ImpersonationGrantStatus(jti);
        var status = Classify(row);
        await _cache.SetAsync(key, status, StatusOptions, cancellationToken: ct);
        ct.ThrowIfCancellationRequested();
        if (status == Available && Classify(row) == Terminal)
        {
            await _cache.SetAsync(key, Terminal, StatusOptions, cancellationToken: ct);
            ct.ThrowIfCancellationRequested();
        }
    }
}
