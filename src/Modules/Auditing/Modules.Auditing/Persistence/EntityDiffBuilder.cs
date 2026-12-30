using System.Globalization;
using GhaylStack.Framework.Core;
using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

namespace GhaylStack.Modules.Auditing.Persistence;

internal static class EntityDiffBuilder
{
    internal sealed record Diff(
        string DbContext,
        string? Schema,
        string Table,
        string EntityName,
        string Key,
        EntityOperation Operation,
        IReadOnlyList<PropertyChange> Changes);

    public static List<Diff> Build(IEnumerable<EntityEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var result = new List<Diff>();
        foreach (var entry in entries)
        {
            if (entry.Entity is IAuditExempt ||
                entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            var changes = ChangesFor(entry);
            if (changes.Count == 0)
            {
                continue;
            }

            var model = entry.Metadata;
            var name = StoredNameAttribute.For(model.ClrType);
            result.Add(new Diff(
                entry.Context.GetType().Name,
                model.GetSchema(),
                model.GetTableName() ?? name,
                name,
                FormatKey(entry),
                OperationFor(entry),
                changes));
        }

        return result;
    }

    private static EntityOperation OperationFor(EntityEntry entry) => entry.State switch
    {
        EntityState.Added => EntityOperation.Insert,
        EntityState.Deleted => EntityOperation.Delete,
        _ when entry.Properties.Any(static member =>
            member.Metadata.Name == "IsDeleted" && member.Metadata.ClrType == typeof(bool) &&
            member.IsModified && member.OriginalValue is false && member.CurrentValue is true)
            => EntityOperation.SoftDelete,
        _ => EntityOperation.Update
    };

    private static List<PropertyChange> ChangesFor(EntityEntry entry)
    {
        var changes = new List<PropertyChange>();
        foreach (var member in entry.Properties)
        {
            var property = member.Metadata;
            var type = Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType;
            if (!Eligible(property, type) || (entry.State == EntityState.Modified && !member.IsModified))
            {
                continue;
            }

            var before = entry.State == EntityState.Added ? null : member.OriginalValue;
            var after = entry.State == EntityState.Deleted ? null : member.CurrentValue;
            if (entry.State == EntityState.Modified && SameValue(before, after))
            {
                continue;
            }

            var protect = Sensitive(property) || AuditValueProtection.ContainsCredential(before)
                || AuditValueProtection.ContainsCredential(after);
            changes.Add(new PropertyChange(
                property.Name, type.Name, Snapshot(before, protect), Snapshot(after, protect), protect));
        }

        return changes;
    }

    private static bool Eligible(IProperty property, Type type) =>
        !property.IsKey() && !property.IsShadowProperty() && !property.IsConcurrencyToken &&
        !property.IsIndexerProperty() && IsScalar(type) &&
        !property.GetContainingForeignKeys().Any(static key => key.IsRequired) &&
        !AuditValueProtection.Ignored(property.PropertyInfo, property.FieldInfo);

    private static bool IsScalar(Type type) =>
        type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) ||
        type == typeof(DateTime) || type == typeof(DateTimeOffset) || type == typeof(Guid) ||
        type == typeof(TimeSpan) || type == typeof(byte[]);

    private static bool SameValue(object? before, object? after) =>
        before is byte[] left && after is byte[] right
            ? left.AsSpan().SequenceEqual(right)
            : Equals(before, after);

    private static bool Sensitive(IProperty property) =>
        AuditValueProtection.Sensitive(property.Name, property.PropertyInfo, property.FieldInfo);

    private static object? Snapshot(object? value, bool protect) => value switch
    {
        null => null,
        _ when protect => AuditValueProtection.Mask,
        byte[] buffer => buffer.ToArray(),
        _ => value
    };

    private static string FormatKey(EntityEntry entry)
    {
        var key = entry.Metadata.FindPrimaryKey();
        return key is null
            ? "<no-key>"
            : string.Join('|', key.Properties.Select(property => KeyPart(entry, property)));
    }

    private static string KeyPart(EntityEntry entry, IProperty property)
    {
        var member = entry.Property(property.Name);
        var value = member.CurrentValue ?? member.OriginalValue;
        var protect = AuditValueProtection.Ignored(property.PropertyInfo, property.FieldInfo)
            || Sensitive(property) || AuditValueProtection.ContainsCredential(value) || value is byte[];
        var text = protect ? AuditValueProtection.Mask : Convert.ToString(value, CultureInfo.InvariantCulture);
        return string.Concat(property.Name, ":", text);
    }
}
