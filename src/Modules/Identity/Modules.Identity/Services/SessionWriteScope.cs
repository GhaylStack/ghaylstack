using System.Transactions;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Services;

/// <summary>One tenant and one database unit of work for all session changes.</summary>
internal sealed class SessionWriteScope(
    IdentityDbContext db, IMultiTenantContextAccessor<AppTenantInfo> tenants)
{
    // Only for non-PostgreSQL test providers without row locks.
    private static readonly SemaphoreSlim TestWriter = new(1, 1);
    private readonly string? _contextTenant = db.TenantInfo?.Id;

    internal static CustomException InvalidTenant() =>
        new UnauthorizedException("Missing or invalid tenant context.").Localized("Error.InvalidTenant");

    internal string RequireTenant(CancellationToken ct, string? expected = null)
    {
        ct.ThrowIfCancellationRequested();
        var tenant = tenants.MultiTenantContext.TenantInfo;
        if (tenant is not { IsActive: true } || string.IsNullOrWhiteSpace(tenant.Id) ||
            tenant.Id != _contextTenant || db.TenantInfo?.Id != tenant.Id ||
            (expected is not null && tenant.Id != expected))
        {
            throw InvalidTenant();
        }

        return tenant.Id;
    }

    internal IQueryable<UserSession> Sessions(string tenant) =>
        db.UserSessions.Where(s => EF.Property<string>(s, "TenantId") == tenant);

    internal IQueryable<GhaylUser> Accounts(string tenant) =>
        db.Users.Where(u => EF.Property<string>(u, "TenantId") == tenant);

    internal async Task<T> WriteAsync<T>(Func<Attempt, CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        var tenant = RequireTenant(ct);
        var serialize = !db.Database.IsNpgsql();
        if (serialize)
        {
            await TestWriter.WaitAsync(ct).ConfigureAwait(false);
        }

        try
        {
            if (!db.Database.IsRelational())
            {
                return await RunAsync(ct).ConfigureAwait(false);
            }

            if (db.Database.CurrentTransaction is { } existing)
            {
                if (!existing.SupportsSavepoints)
                {
                    throw new InvalidOperationException("Session changes require transaction savepoints.");
                }

                var savepoint = "session_" + Guid.NewGuid().ToString("N");
                await existing.CreateSavepointAsync(savepoint, ct).ConfigureAwait(false);
                try
                {
                    return await RunAsync(ct, token => existing.ReleaseSavepointAsync(savepoint, token))
                        .ConfigureAwait(false);
                }
                catch
                {
                    await existing.RollbackToSavepointAsync(savepoint, CancellationToken.None).ConfigureAwait(false);
                    throw;
                }
            }

            if (Transaction.Current is not null)
            {
                // Leave completion to the outer owner. A failed vote aborts the transaction.
                using var vote = new TransactionScope(TransactionScopeOption.Required, TransactionScopeAsyncFlowOption.Enabled);
                var result = await RunAsync(ct).ConfigureAwait(false);
                vote.Complete();
                return result;
            }

            return await db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
                return await RunAsync(token, transaction.CommitAsync).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            if (serialize)
            {
                TestWriter.Release();
            }
        }

        async Task<T> RunAsync(CancellationToken token, Func<CancellationToken, Task>? commit = null)
        {
            RequireTenant(token, tenant);
            // Never flush or discard another operation's pending changes.
            if (db.ChangeTracker.HasChanges())
            {
                throw new InvalidOperationException("Session changes require a clean unit of work.");
            }

            var attempt = new Attempt(this, db, tenant);
            try
            {
                var result = await operation(attempt, token).ConfigureAwait(false);
                if (db.Database.IsRelational())
                {
                    RequireTenant(token, tenant);
                }

                if (commit is not null)
                {
                    await commit(token).ConfigureAwait(false);
                }

                return result;
            }
            catch
            {
                attempt.Detach();
                throw;
            }
        }
    }

    internal sealed class Attempt(SessionWriteScope owner, IdentityDbContext db, string tenant)
    {
        // Lock only this tenant's candidates, in one order across single and batch writers.
        // The outer EF query retains the configured tenant filter as well.
        private const string LockRows = $$"""
            SELECT * FROM "{{IdentityModuleConstants.SchemaName}}"."UserSessions"
            WHERE "TenantId" = {0} AND "Id" = ANY ({1})
            ORDER BY "Id" FOR UPDATE
            """;

        private readonly HashSet<Guid> _sessions = [];
        private string? _account;

        internal string Tenant => tenant;
        internal IQueryable<UserSession> Sessions => owner.Sessions(tenant);
        internal IQueryable<GhaylUser> Accounts => owner.Accounts(tenant);

        internal void Check(CancellationToken ct) => owner.RequireTenant(ct, tenant);

        internal Task<int> SaveAsync(CancellationToken ct)
        {
            Check(ct);
            return db.SaveChangesAsync(ct);
        }

        internal void Add(UserSession session)
        {
            _sessions.Add(session.Id);
            db.UserSessions.Add(session);
            db.Entry(session).Property<string>("TenantId").CurrentValue = tenant;
        }

        internal void RefreshAccount(string userId)
        {
            _account = userId;
            foreach (var entry in db.ChangeTracker.Entries<GhaylUser>().Where(x => x.Entity.Id == userId).ToArray())
            {
                entry.State = EntityState.Detached;
            }
        }

        internal async Task<List<UserSession>> LockAsync(Guid[] ids, CancellationToken ct)
        {
            Check(ct);
            if (ids.Length == 0)
            {
                return [];
            }

            _sessions.UnionWith(ids);
            // Tracking queries reuse instances even when the database returned newer values.
            // Only evict clean candidates. Keep unrelated entities and their identity maps intact.
            foreach (var entry in db.ChangeTracker.Entries<UserSession>().Where(x => _sessions.Contains(x.Entity.Id)).ToArray())
            {
                entry.State = EntityState.Detached;
            }

            var query = db.Database.IsNpgsql()
                ? db.UserSessions.FromSqlRaw(LockRows, tenant, ids)
                : Sessions.Where(s => ids.Contains(s.Id));
            var rows = await query.AsTracking().Where(s => EF.Property<string>(s, "TenantId") == tenant)
                .ToListAsync(ct).ConfigureAwait(false);
            Check(ct);
            return rows;
        }

        internal void Detach()
        {
            foreach (var entry in db.ChangeTracker.Entries().ToArray())
            {
                if ((entry.Entity is UserSession session && _sessions.Contains(session.Id)) ||
                    (entry.Entity is GhaylUser account && account.Id == _account))
                {
                    entry.State = EntityState.Detached;
                }
            }
        }
    }
}
