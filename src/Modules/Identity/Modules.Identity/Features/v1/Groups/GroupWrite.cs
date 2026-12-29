using System.Data;
using System.Runtime.ExceptionServices;
using System.Security.Claims;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Features.v1.Groups;

internal static class GroupWrite
{
    internal static (string AuditId, string Subject) Actor(IdentityDbContext db, ICurrentUser current)
    {
        if (!current.IsAuthenticated())
        {
            throw new UnauthorizedException();
        }

        var tenant = GroupViews.Tenant(db);
        var home = current.GetTenant();
        if (string.IsNullOrWhiteSpace(home) || (home != tenant && home != MultitenancyConstants.Root.Id))
        {
            throw new UnauthorizedException("Invalid tenant context.").Localized("Error.InvalidTenant");
        }

        Guid id;
        try
        {
            id = current.GetUserId();
        }
        catch (FormatException)
        {
            throw new UnauthorizedException();
        }

        if (id == Guid.Empty)
        {
            throw new UnauthorizedException();
        }

        // Match the exact signed subject for permission lookup under a root data-tenant override.
        string? subject = null;
        foreach (var claim in current.GetUserClaims() ?? [])
        {
            if (claim.Type == ClaimConstants.Tenant && claim.Value != home)
            {
                throw new UnauthorizedException();
            }

            if (claim.Type is ClaimTypes.NameIdentifier or "sub")
            {
                if (!Guid.TryParse(claim.Value, out var signedId) || signedId != id ||
                    (subject != null && subject != claim.Value))
                {
                    throw new UnauthorizedException();
                }

                subject = claim.Value;
            }
        }

        var text = id.ToString("D");
        return (text, subject ?? text);
    }

    internal static async Task<string> AuthorizedActorAsync(
        IdentityDbContext db, ICurrentUser current, IUserPermissionService permissions,
        string permission, CancellationToken token)
    {
        var actor = Actor(db, current);
        if (!await permissions.HasPermissionAsync(actor.Subject, permission, token).ConfigureAwait(false))
        {
            throw new ForbiddenException();
        }

        return actor.AuditId;
    }

    internal static async Task<T> SaveAsync<T>(
        IdentityDbContext db, Func<CancellationToken, Task<T>> stage, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var tenant = GroupViews.Tenant(db);
        var relational = db.Database.IsRelational();
        var postgres = db.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL";

        async Task<T> WriteAsync(CancellationToken ct)
        {
            // The name index is nonunique. Serialize competing group writers for this tenant.
            // Read committed obtains the authoritative snapshot after waiting for this lock.
            if (postgres)
            {
                var key = "identity:groups:" + tenant;
                await db.Database.ExecuteSqlAsync(
                    $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", ct).ConfigureAwait(false);
            }

            var result = await stage(ct).ConfigureAwait(false);
            await db.SaveChangesAsync(acceptAllChangesOnSuccess: false, ct).ConfigureAwait(false);
            return result;
        }

        if (!relational || db.Database.CurrentTransaction != null)
        {
            var result = await WriteAsync(token).ConfigureAwait(false);
            db.ChangeTracker.AcceptAllChanges();
            return result;
        }

        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            var isolation = postgres ? IsolationLevel.ReadCommitted : IsolationLevel.Serializable;
            await using var transaction = await db.Database.BeginTransactionAsync(isolation, ct).ConfigureAwait(false);
            var prior = db.ChangeTracker.Entries()
                .Where(entry => entry.State != EntityState.Unchanged)
                .Select(entry => entry.Entity).ToHashSet(ReferenceEqualityComparer.Instance);
            try
            {
                var result = await WriteAsync(ct).ConfigureAwait(false);
                await transaction.CommitAsync(ct).ConfigureAwait(false);
                db.ChangeTracker.AcceptAllChanges();
                return result;
            }
            catch
            {
                // Never carry a rolled-back membership or group mutation into a provider retry.
                foreach (var entry in db.ChangeTracker.Entries().Where(entry =>
                    entry.Entity is Group or GroupRole or UserGroup &&
                    entry.State != EntityState.Unchanged && !prior.Contains(entry.Entity)).ToArray())
                {
                    entry.State = EntityState.Detached;
                }

                throw;
            }
        }, token).ConfigureAwait(false);
    }

    internal static async Task InvalidateAsync(IUserPermissionService permissions, IEnumerable<string> users)
    {
        // A cancelled request cannot undo a save. Try every affected subject even on partial cache failure.
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        List<Exception>? failures = null;
        foreach (var id in users.Distinct(StringComparer.Ordinal))
        {
            try
            {
                await permissions.InvalidatePermissionCacheAsync(id, budget.Token).ConfigureAwait(false);
            }
            catch (Exception failure)
            {
                (failures ??= []).Add(failure);
            }
        }

        if (failures is { Count: 1 })
        {
            ExceptionDispatchInfo.Throw(failures[0]);
        }

        if (failures != null)
        {
            throw new AggregateException(failures);
        }
    }
}
