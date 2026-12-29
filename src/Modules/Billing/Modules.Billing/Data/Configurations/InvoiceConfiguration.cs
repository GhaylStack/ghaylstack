using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Billing.Data.Configurations;

public sealed class InvoiceConfiguration : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Invoices", "billing");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.Currency);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.TenantId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.InvoiceNumber).HasMaxLength(64).IsRequired();
        builder.Property(row => row.Status).HasConversion<int>();
        builder.Property(row => row.Purpose).HasConversion<int>().HasDefaultValue(InvoicePurpose.Usage);
        builder.Property(row => row.PeriodStartUtc).IsRequired(false);
        builder.Property(row => row.PeriodEndUtc).IsRequired(false);
        builder.Property(row => row.Notes).HasMaxLength(2048);

        builder.OwnsOne(row => row.SubtotalAmount, money =>
        {
            money.Property(row => row.Amount).HasColumnName("SubtotalAmount").HasPrecision(18, 4).IsRequired();
            money.Property(row => row.Currency).HasColumnName("Currency").HasMaxLength(8).IsRequired();
        });
        builder.Navigation(row => row.SubtotalAmount).IsRequired();

        builder.HasMany(row => row.LineItems)
            .WithOne()
            .HasForeignKey(item => item.InvoiceId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(row => row.LineItems).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(row => new { row.TenantId, row.PeriodYear, row.PeriodMonth, row.Purpose })
            .IsUnique()
            .HasFilter("\"Purpose\" <> 2")
            .HasDatabaseName("ux_invoices_tenant_period_purpose");
        builder.HasIndex(row => row.Status);
        builder.HasIndex(row => row.InvoiceNumber)
            .IsUnique();
    }
}
