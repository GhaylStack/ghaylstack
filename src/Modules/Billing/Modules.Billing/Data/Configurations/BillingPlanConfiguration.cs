using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text.Json;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RateTable = System.Collections.Generic.Dictionary<GhaylStack.Framework.Shared.Quota.QuotaResource, decimal>;

namespace GhaylStack.Modules.Billing.Data.Configurations;

public sealed class BillingPlanConfiguration : IEntityTypeConfiguration<BillingPlan>
{
    public void Configure(EntityTypeBuilder<BillingPlan> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Plans", "billing").HasKey(plan => plan.Id);
        builder.Ignore(plan => plan.DomainEvents);
        builder.Property(plan => plan.Key).HasMaxLength(64).IsRequired();
        builder.HasIndex(plan => plan.Key).IsUnique();
        builder.Property(plan => plan.Name).HasMaxLength(128).IsRequired();
        builder.Property(plan => plan.IsActive).IsRequired();
        builder.Property(plan => plan.CreatedAtUtc).IsRequired();
        builder.Property(plan => plan.UpdatedAtUtc).IsRequired(false);

        builder.Ignore(plan => plan.TermMonths);
        builder.Ignore(plan => plan.TermPrice);
        builder.Ignore(plan => plan.Currency);
        builder.Property(plan => plan.Interval).HasConversion<int>().HasDefaultValue(PlanInterval.Monthly);
        builder.OwnsMoney(plan => plan.MonthlyBasePrice, "MonthlyBasePrice");
        builder.OwnsMoney(plan => plan.AnnualPrice, "AnnualPrice", "AnnualPriceCurrency", required: false);

        ConfigureOverageRates(builder);
    }

    private static void ConfigureOverageRates(EntityTypeBuilder<BillingPlan> builder)
    {
        // Track the order read from jsonb, even if it differs from the order originally written.
        var changes = new ValueComparer<RateTable>(
            (a, b) => ReferenceEquals(a, b) || (a != null && b != null && a.SequenceEqual(b)),
            rates => HashRates(rates),
            rates => new RateTable(rates, rates.Comparer));

        builder.Ignore(plan => plan.OverageRates);
        builder.Property<RateTable>("_overageRates")
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .HasConversion<string>(
                rates => JsonSerializer.Serialize(rates, JsonSerializerOptions.Default),
                json => ReadRates(json),
                changes)
            .HasColumnName("OverageRates")
            .HasColumnType("jsonb")
            .HasDefaultValueSql("'{}'::jsonb")
            .IsRequired();
    }

    private static RateTable ReadRates(string? json)
        => string.IsNullOrWhiteSpace(json)
            ? []
            : JsonSerializer.Deserialize<RateTable>(json, JsonSerializerOptions.Default) ?? [];

    private static int HashRates(RateTable rates)
    {
        var hash = new HashCode();
        foreach (var (resource, rate) in rates)
        {
            hash.Add(resource);
            hash.Add(rate);
        }

        return hash.ToHashCode();
    }
}

internal static class BillingMapping
{
    internal static void OwnsMoney<TOwner>(
        this EntityTypeBuilder<TOwner> owner,
        Expression<Func<TOwner, Money?>> navigation,
        string amountColumn,
        string currencyColumn = "Currency",
        bool required = true)
        where TOwner : class
    {
        // Optional prices may be absent. A present price always has both components.
        var price = owner.OwnsOne(navigation);
        price.Property(value => value.Amount).HasColumnName(amountColumn).HasPrecision(18, 4).IsRequired();
        price.Property(value => value.Currency).HasColumnName(currencyColumn).HasMaxLength(8).IsRequired();
        owner.Navigation(navigation).IsRequired(required);
    }

    internal static void HasEntryCollection<TOwner, TEntry>(
        this EntityTypeBuilder<TOwner> owner,
        Expression<Func<TOwner, IEnumerable<TEntry>?>> entries,
        Expression<Func<TEntry, object?>> ownerId)
        where TOwner : class
        where TEntry : class
    {
        owner.HasMany(entries).WithOne().HasForeignKey(ownerId).OnDelete(DeleteBehavior.Cascade);
        owner.Navigation(entries).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}
