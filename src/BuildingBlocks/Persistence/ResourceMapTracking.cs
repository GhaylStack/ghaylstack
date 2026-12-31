using System;
using System.Collections.Generic;
using GhaylStack.Framework.Shared.Quota;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace GhaylStack.Framework.Persistence;

/// <summary>Tracks resource entries in the order exposed by each dictionary.</summary>
public static class ResourceMapTracking
{
    /// <summary>Snapshots billing rates with the original key comparer.</summary>
    public static ValueComparer<Dictionary<QuotaResource, decimal>> Rates() =>
        new(
            (left, right) => SameEntries(left, right),
            map => OrderedHash(map),
            map => map == null ? null! : new Dictionary<QuotaResource, decimal>(map, map.Comparer));

    /// <summary>Snapshots tenant limits with the default resource comparer.</summary>
    public static ValueComparer<Dictionary<QuotaResource, long>> Limits() =>
        new(
            (left, right) => SameEntries(left, right),
            map => OrderedHash(map),
            map => map == null ? null! : new Dictionary<QuotaResource, long>(map));

    private static bool SameEntries<TValue>(
        Dictionary<QuotaResource, TValue>? left,
        Dictionary<QuotaResource, TValue>? right)
        where TValue : struct, IEquatable<TValue>
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null || left.Count != right.Count)
        {
            return false;
        }

        // Compare stored keys directly. A lookup could treat distinct resources as equal.
        using var cursor = right.GetEnumerator();
        foreach (var (resource, value) in left)
        {
            if (!cursor.MoveNext() || cursor.Current.Key != resource || !value.Equals(cursor.Current.Value))
            {
                return false;
            }
        }

        return true;
    }

    private static int OrderedHash<TValue>(Dictionary<QuotaResource, TValue>? map)
        where TValue : struct
    {
        if (map is null)
        {
            return 0;
        }

        var hash = new HashCode();
        foreach (var (resource, value) in map)
        {
            hash.Add(resource);
            hash.Add(value);
        }

        return hash.ToHashCode();
    }
}
