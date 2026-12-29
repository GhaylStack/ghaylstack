using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Billing.Data.Configurations;

public sealed class SubscriptionConfiguration : IEntityTypeConfiguration<Subscription>
{
    public void Configure(EntityTypeBuilder<Subscription> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Subscriptions", "billing");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.TenantId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.PlanId).IsRequired();
        builder.Property(row => row.Status).HasConversion<int>();

        builder.HasIndex(row => new { row.TenantId, row.Status });
        builder.HasIndex(row => row.TenantId)
            .IsUnique()
            .HasFilter("\"Status\" = 0")
            .HasDatabaseName("ux_subscriptions_tenantid_active");
    }
}
