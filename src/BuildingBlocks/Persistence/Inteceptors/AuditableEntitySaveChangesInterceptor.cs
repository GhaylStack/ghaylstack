using System.Collections.Concurrent;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GhaylStack.Framework.Persistence.Inteceptors;

/// <summary>Applies audit stamps and converts soft deletions before EF saves tracked changes.</summary>
/// <param name="currentUser">Provides the actor for each save.</param>
/// <param name="timeProvider">Provides the UTC time for each save.</param>
public sealed class AuditableEntitySaveChangesInterceptor(ICurrentUser currentUser, TimeProvider timeProvider)
    : SaveChangesInterceptor
{
    private readonly ConcurrentDictionary<DbContext, byte> _active = new(ReferenceEqualityComparer.Instance);

    /// <inheritdoc />
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Prepare(eventData.Context);
        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(eventData);
        Prepare(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Prepare(DbContext? context)
    {
        if (context is null || !_active.TryAdd(context, 0))
        {
            return;
        }

        try
        {
            var now = timeProvider.GetUtcNow();
            var actor = currentUser.IsAuthenticated() ? currentUser.GetUserId().ToString("D") : null;
            var rows = SaveRow.Capture(context);

            // Keep pending edits on the removed row and undo cascade deletions in owner-first order.
            foreach (var row in rows)
            {
                if (row.SoftDelete)
                {
                    row.Entry.State = EntityState.Modified;
                }
                else if (row.Restore)
                {
                    row.Entry.State = EntityState.Unchanged;
                }
            }

            foreach (var row in rows)
            {
                row.Stamp(actor, now);
            }
        }
        finally
        {
            _active.TryRemove(context, out _);
        }
    }
}

internal static class EntityEntryExtensions
{
    public static bool HasChangedOwnedEntities(this EntityEntry entry)
    {
        foreach (var row in SaveRow.Capture(entry.Context))
        {
            if (ReferenceEquals(row.Entry.Metadata, entry.Metadata) && ReferenceEquals(row.Entry.Entity, entry.Entity))
            {
                return row.HasChangedDescendant;
            }
        }

        return false;
    }
}

// Only the captured state participates in decisions, even if EF fixes up relationships during writes.
file sealed class SaveRow(EntityEntry entry)
{
    private readonly IForeignKey? _ownership = entry.Metadata.FindOwnership();
    private List<SaveRow>? _children;
    private bool _belowSoftDelete;

    internal EntityEntry Entry { get; } = entry;
    internal EntityState State { get; } = entry.State;
    internal bool HasChangedDescendant { get; private set; }
    internal bool Restore => State == EntityState.Deleted && _belowSoftDelete;
    internal bool SoftDelete => State == EntityState.Deleted && !_belowSoftDelete && Entry.Entity is ISoftDeletable;

    internal void Stamp(string? actor, DateTimeOffset now)
    {
        if (SoftDelete)
        {
            Entry.Property(nameof(ISoftDeletable.IsDeleted)).CurrentValue = true;
            Entry.Property(nameof(ISoftDeletable.DeletedBy)).CurrentValue = actor;
            Entry.Property(nameof(ISoftDeletable.DeletedOnUtc)).CurrentValue = now;
            return;
        }

        if (Entry.Entity is not IAuditableEntity)
        {
            return;
        }

        if (State == EntityState.Added)
        {
            Entry.Property(nameof(IAuditableEntity.CreatedBy)).CurrentValue = actor;
            Entry.Property(nameof(IAuditableEntity.CreatedOnUtc)).CurrentValue = now;
        }
        else if (State == EntityState.Modified || (State == EntityState.Unchanged && HasChangedDescendant))
        {
            Entry.Property(nameof(IAuditableEntity.LastModifiedBy)).CurrentValue = actor;
            Entry.Property(nameof(IAuditableEntity.LastModifiedOnUtc)).CurrentValue = now;
        }
    }

    internal static List<SaveRow> Capture(DbContext context)
    {
        var rows = context.ChangeTracker.Entries().Select(static e => new SaveRow(e)).ToList();
        var indexes = IndexPrincipals(rows);
        if (indexes.Count == 0)
        {
            return rows;
        }

        var ordered = new List<SaveRow>(rows.Count);
        foreach (var row in rows)
        {
            if (row._ownership is { } link
                && row.ReadKey(link.Properties) is { } values
                && indexes[link.PrincipalKey].TryGetValue(values, out var owner)
                && link.PrincipalEntityType.IsAssignableFrom(owner.Entry.Metadata))
            {
                (owner._children ??= []).Add(row);
            }
            else
            {
                ordered.Add(row);
            }
        }

        // EF ownership is a forest. Grow the root list into a breadth-first traversal.
        for (var i = 0; i < ordered.Count; i++)
        {
            var parent = ordered[i];
            if (parent._children is not { } children)
            {
                continue;
            }

            foreach (var child in children)
            {
                child._belowSoftDelete = parent._belowSoftDelete || parent.SoftDelete;
                ordered.Add(child);
            }
        }

        for (var i = ordered.Count - 1; i >= 0; i--)
        {
            var parent = ordered[i];
            parent.HasChangedDescendant = parent._children?.Exists(static child =>
                child.HasChangedDescendant || child.State is EntityState.Added or EntityState.Modified or EntityState.Deleted) == true;
        }

        return ordered;
    }

    private static Dictionary<IKey, Dictionary<object[], SaveRow>> IndexPrincipals(List<SaveRow> rows)
    {
        // Several ownerships may share a key. A different key on the same entity has its own index.
        Dictionary<IKey, Dictionary<object[], SaveRow>> indexes = new(ReferenceEqualityComparer.Instance);
        foreach (var row in rows)
        {
            if (row._ownership?.PrincipalKey is { } key && !indexes.ContainsKey(key))
            {
                indexes[key] = new Dictionary<object[], SaveRow>(new KeyComparer(key));
            }
        }

        if (indexes.Count != 0)
        {
            foreach (var row in rows)
            {
                foreach (var key in row.Entry.Metadata.GetKeys())
                {
                    if (indexes.TryGetValue(key, out var owners) && row.ReadKey(key.Properties) is { } values)
                    {
                        owners[values] = row;
                    }
                }
            }
        }

        return indexes;
    }

    private object[]? ReadKey(IReadOnlyList<IProperty> properties)
    {
        var values = new object[properties.Count];
        for (var i = 0; i < properties.Count; i++)
        {
            if (Entry.Property(properties[i].Name).CurrentValue is not { } value)
            {
                return null;
            }

            values[i] = value;
        }

        return values;
    }

    private sealed class KeyComparer(IKey key) : IEqualityComparer<object[]>
    {
        public bool Equals(object[]? x, object[]? y)
        {
            if (x is null || y is null)
            {
                return ReferenceEquals(x, y);
            }

            for (var i = 0; i < key.Properties.Count; i++)
            {
                if (!key.Properties[i].GetKeyValueComparer().Equals(x[i], y[i]))
                {
                    return false;
                }
            }

            return true;
        }

        public int GetHashCode(object[] obj)
        {
            var hash = new HashCode();
            for (var i = 0; i < key.Properties.Count; i++)
            {
                hash.Add(key.Properties[i].GetKeyValueComparer().GetHashCode(obj[i]));
            }

            return hash.ToHashCode();
        }
    }
}
