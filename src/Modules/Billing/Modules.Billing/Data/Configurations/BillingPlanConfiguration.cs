using System.Text.Json;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Billing.Data.Configurations;

public sealed class BillingPlanConfiguration : IEntityTypeConfiguration<BillingPlan>
{
    public void Configure(EntityTypeBuilder<BillingPlan> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("Plans", "billing");
        builder.HasKey(plan => plan.Id);
        builder.Property(plan => plan.Key).HasMaxLength(64).IsRequired();
        builder.HasIndex(plan => plan.Key).IsUnique();
        builder.Property(plan => plan.Name).HasMaxLength(128).IsRequired();
        builder.Property(plan => plan.IsActive).IsRequired();
        builder.Property(plan => plan.CreatedAtUtc).IsRequired();
        builder.Property(plan => plan.UpdatedAtUtc).IsRequired(false);
        builder.Property(plan => plan.Interval).HasConversion<int>().HasDefaultValue(PlanInterval.Monthly);

        builder.Ignore(plan => plan.DomainEvents);
        builder.Ignore(plan => plan.Currency);
        builder.Ignore(plan => plan.TermPrice);
        builder.Ignore(plan => plan.TermMonths);

        builder.OwnsOne(plan => plan.MonthlyBasePrice, price =>
        {
            price.Property(value => value.Amount).HasColumnName("MonthlyBasePrice").HasPrecision(18, 4).IsRequired();
            price.Property(value => value.Currency).HasColumnName("Currency").HasMaxLength(8).IsRequired();
        });
        builder.Navigation(plan => plan.MonthlyBasePrice).IsRequired();

        builder.OwnsOne(plan => plan.AnnualPrice, price =>
        {
            price.Property(value => value.Amount).HasColumnName("AnnualPrice").HasPrecision(18, 4).IsRequired();
            price.Property(value => value.Currency).HasColumnName("AnnualPriceCurrency").HasMaxLength(8).IsRequired();
        });
        builder.Navigation(plan => plan.AnnualPrice).IsRequired(false);

        MapRates(builder);
    }

    private static void MapRates(EntityTypeBuilder<BillingPlan> builder)
    {
        // jsonb may reorder keys during a round trip. Snapshot each loaded dictionary
        // in its observed order and keep future in-place edits separate from that copy.
        var comparer = new ValueComparer<Dictionary<QuotaResource, decimal>>(
            (left, right) => left == right || (left != null && right != null && left.SequenceEqual(right)),
            rates => OrderedHash(rates),
            rates => new Dictionary<QuotaResource, decimal>(rates, rates.Comparer));

        builder.Ignore(plan => plan.OverageRates);
        builder.Property<Dictionary<QuotaResource, decimal>>("_overageRates")
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .HasColumnName("OverageRates")
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'{}'::jsonb")
            .HasConversion(rates => JsonSerializer.Serialize(rates, (JsonSerializerOptions?)null),
                json => ReadRates(json), comparer)
            .IsRequired();
    }

    private static Dictionary<QuotaResource, decimal> ReadRates(string json)
        => string.IsNullOrWhiteSpace(json)
            ? []
            : JsonSerializer.Deserialize<Dictionary<QuotaResource, decimal>>(json) ?? [];

    private static int OrderedHash(Dictionary<QuotaResource, decimal> rates)
    {
        var hash = new HashCode();
        foreach (var (resource, amount) in rates)
        {
            hash.Add(resource);
            hash.Add(amount);
        }

        return hash.ToHashCode();
    }
}
