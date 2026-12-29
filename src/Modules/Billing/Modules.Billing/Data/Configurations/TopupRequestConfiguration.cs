using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Billing.Data.Configurations;

public sealed class TopupRequestConfiguration : IEntityTypeConfiguration<TopupRequest>
{
    public void Configure(EntityTypeBuilder<TopupRequest> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("TopupRequests", "billing");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.TenantId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.Note).HasMaxLength(512);
        builder.Property(row => row.DecisionNote).HasMaxLength(512);
        builder.Property(row => row.RequestedBy).HasMaxLength(64);
        builder.Property(row => row.Status).HasConversion<int>();

        builder.OwnsOne(row => row.Amount, money =>
        {
            money.Property(row => row.Amount).HasColumnName("Amount").HasPrecision(18, 4).IsRequired();
            money.Property(row => row.Currency).HasColumnName("Currency").HasMaxLength(8).IsRequired();
        });
        builder.Navigation(row => row.Amount).IsRequired();

        builder.HasIndex(row => new { row.TenantId, row.Status });
        builder.HasIndex(row => row.InvoiceId);
    }
}
