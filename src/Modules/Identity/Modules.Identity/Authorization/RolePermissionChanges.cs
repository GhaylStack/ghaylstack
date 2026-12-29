using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Authorization;

/// <summary>One atomic change to the permission claims of a single tenant role.</summary>
internal sealed class RolePermissionChanges
{
    private readonly List<GhaylRoleClaim> _removed = [];
    private readonly List<string> _added = [];

    internal IReadOnlyList<string> Added => _added;
    internal IReadOnlyList<GhaylRoleClaim> Removed => _removed;
    internal int Skipped { get; private set; }
    internal int Count => _added.Count + _removed.Count;

    internal static RolePermissionChanges Compare(
        string roleId,
        IEnumerable<GhaylRoleClaim> stored,
        IEnumerable<string> requested,
        bool removeObsolete)
    {
        var changes = new RolePermissionChanges();
        var pending = requested.Where(static key => !string.IsNullOrWhiteSpace(key))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var claim in stored)
        {
            if (claim.RoleId != roleId || claim.ClaimType != ClaimConstants.Permission ||
                (claim.ClaimValue is not null && pending.Remove(claim.ClaimValue)))
            {
                continue;
            }

            if (removeObsolete)
            {
                changes._removed.Add(claim);
            }
            else
            {
                changes.Skipped++;
            }
        }

        changes._added.AddRange(pending);
        return changes;
    }

    internal async Task SaveAsync(
        IdentityDbContext context,
        string roleId,
        string actorId,
        DateTimeOffset createdOn,
        CancellationToken cancellationToken)
    {
        if (Count == 0)
        {
            return;
        }

        var additions = _added.ConvertAll(value => new GhaylRoleClaim
        {
            RoleId = roleId,
            ClaimType = ClaimConstants.Permission,
            ClaimValue = value,
            CreatedBy = actorId,
            CreatedOn = createdOn
        });

        try
        {
            context.RoleClaims.RemoveRange(_removed);
            context.RoleClaims.AddRange(additions);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // Leave other work in the tenant scope intact, including unrelated claims.
            foreach (var claim in additions.Concat(_removed))
            {
                context.Entry(claim).State = EntityState.Detached;
            }

            throw;
        }
    }
}
