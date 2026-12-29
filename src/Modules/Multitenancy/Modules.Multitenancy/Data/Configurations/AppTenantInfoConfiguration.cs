using GhaylStack.Framework.Shared.Multitenancy;
using Limits = System.Collections.Generic.Dictionary<GhaylStack.Framework.Shared.Quota.QuotaResource, long>;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using System.Text.Json;

namespace GhaylStack.Modules.Multitenancy.Data.Configurations;

public class AppTenantInfoConfiguration : IEntityTypeConfiguration<AppTenantInfo>
{
    public void Configure(EntityTypeBuilder<AppTenantInfo> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Tenants", "tenant");

        builder.Property(row => row.Plan).HasMaxLength(64);

        // A mutable quota map needs its own snapshot. Entry order is part of its comparison.
        var changes = new ValueComparer<Limits>(
            (left, right) => ReferenceEquals(left, right)
                || (left != null && right != null && left.SequenceEqual(right)),
            limits => OrderedHash(limits),
            limits => new Limits(limits));

        builder.Property(row => row.QuotaLimits)
            .HasColumnType("jsonb")
            .HasConversion(
                limits => JsonSerializer.Serialize(limits, (JsonSerializerOptions?)null),
                payload => ReadLimits(payload),
                changes);
    }

    private static Limits ReadLimits(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            return [];
        }

        return JsonSerializer.Deserialize<Limits>(payload) ?? [];
    }

    private static int OrderedHash(Limits limits)
    {
        var hash = new HashCode();
        foreach (var entry in limits)
        {
            hash.Add(entry.Key);
            hash.Add(entry.Value);
        }

        return hash.ToHashCode();
    }
}
