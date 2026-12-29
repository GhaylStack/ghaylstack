using System.Collections.Concurrent;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GhaylStack.Framework.Persistence.Inteceptors;

public sealed class AuditableEntitySaveChangesInterceptor(
    ICurrentUser currentUser,
    TimeProvider timeProvider) : SaveChangesInterceptor
{
    private readonly ConcurrentDictionary<DbContext, byte> _inProgress = new(ReferenceEqualityComparer.Instance);

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Stamp(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(SavingChanges(eventData, result));
    }

    private void Stamp(DbContext? context)
    {
        if (context is null || !_inProgress.TryAdd(context, 0))
        {
            return;
        }

        try
        {
            var now = timeProvider.GetUtcNow();
            var actor = currentUser.IsAuthenticated() ? currentUser.GetUserId().ToString() : null;
            var entries = context.ChangeTracker.Entries().ToArray();
            var owned = new OwnedEntries(entries);

            foreach (var entry in entries)
            {
                if (entry.State == EntityState.Deleted && entry.Entity is ISoftDeletable)
                {
                    entry.State = EntityState.Modified;
                    entry.Property(nameof(ISoftDeletable.IsDeleted)).CurrentValue = true;
                    entry.Property(nameof(ISoftDeletable.DeletedOnUtc)).CurrentValue = now;
                    entry.Property(nameof(ISoftDeletable.DeletedBy)).CurrentValue = actor;
                    owned.RestoreDeleted(entry);
                }
                else if (entry.Entity is IAuditableEntity)
                {
                    StampAudit(entry, owned, now, actor);
                }
            }
        }
        finally
        {
            _inProgress.TryRemove(context, out _);
        }
    }

    private static void StampAudit(EntityEntry entry, OwnedEntries owned, DateTimeOffset now, string? actor)
    {
        if (entry.State == EntityState.Added)
        {
            entry.Property(nameof(IAuditableEntity.CreatedOnUtc)).CurrentValue = now;
            entry.Property(nameof(IAuditableEntity.CreatedBy)).CurrentValue = actor;
        }
        else if (entry.State == EntityState.Modified ||
                 (entry.State == EntityState.Unchanged && owned.HasChanges(entry)))
        {
            entry.Property(nameof(IAuditableEntity.LastModifiedOnUtc)).CurrentValue = now;
            entry.Property(nameof(IAuditableEntity.LastModifiedBy)).CurrentValue = actor;
        }
    }
}

internal static class EntityEntryExtensions
{
    public static bool HasChangedOwnedEntities(this EntityEntry entry)
        => new OwnedEntries(entry.Context.ChangeTracker.Entries()).HasChanges(entry);
}

// Index the ownership edges once per save, including removed collection members.
// Matching through EF's comparers respects composite, converted and shadow keys.
internal sealed class OwnedEntries(IEnumerable<EntityEntry> entries)
{
    private readonly ILookup<OwnerKey, EntityEntry> _children = entries
        .Where(entry => entry.Metadata.IsOwned())
        .ToLookup(child =>
        {
            var ownership = child.Metadata.FindOwnership()!;
            return new OwnerKey(ownership.PrincipalKey, child, ownership.Properties);
        });

    internal bool HasChanges(EntityEntry owner)
        => Children(owner).Any(child => child.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
            || HasChanges(child));

    internal void RestoreDeleted(EntityEntry owner)
    {
        foreach (var child in Children(owner))
        {
            if (child.State == EntityState.Deleted)
            {
                child.State = EntityState.Unchanged;
            }

            RestoreDeleted(child);
        }
    }

    private IEnumerable<EntityEntry> Children(EntityEntry owner)
    {
        if (_children.Count == 0)
        {
            yield break;
        }

        foreach (var key in owner.Metadata.GetKeys())
        {
            foreach (var child in _children[new OwnerKey(key, owner, key.Properties)])
            {
                yield return child;
            }
        }
    }

    private readonly record struct OwnerKey(IKey Key, EntityEntry Entry, IReadOnlyList<IProperty> Fields)
    {
        private object? Value(int index) => Entry.Property(Fields[index].Name).CurrentValue;

        public bool Equals(OwnerKey other)
        {
            if (!ReferenceEquals(Key, other.Key))
            {
                return false;
            }

            for (var i = 0; i < Fields.Count; i++)
            {
                if (!Key.Properties[i].GetKeyValueComparer().Equals(Value(i), other.Value(i)))
                {
                    return false;
                }
            }

            return true;
        }

        public override int GetHashCode()
        {
            var hash = new HashCode();
            hash.Add(Key);
            for (var i = 0; i < Fields.Count; i++)
            {
                var value = Value(i);
                hash.Add(value is null ? 0 : Key.Properties[i].GetKeyValueComparer().GetHashCode(value));
            }

            return hash.ToHashCode();
        }
    }
}
