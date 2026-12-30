using System;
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

        builder.ToTable("Invoices", "billing").HasKey(invoice => invoice.Id);
        builder.Ignore(invoice => invoice.DomainEvents);
        builder.Property(invoice => invoice.InvoiceNumber).HasMaxLength(64).IsRequired();
        builder.HasIndex(invoice => invoice.InvoiceNumber).IsUnique();
        builder.Property(invoice => invoice.Status).HasConversion<int>();
        builder.HasIndex(invoice => invoice.Status);
        builder.Property(invoice => invoice.Notes).HasMaxLength(2048).IsRequired(false);

        ConfigurePeriod(builder);
        builder.Ignore(invoice => invoice.Currency);
        builder.OwnsMoney(invoice => invoice.SubtotalAmount, "SubtotalAmount");
        builder.HasEntryCollection(invoice => invoice.LineItems, line => line.InvoiceId);
    }

    private static void ConfigurePeriod(EntityTypeBuilder<Invoice> builder)
    {
        builder.Property(invoice => invoice.TenantId).HasMaxLength(64).IsRequired();
        builder.Property(invoice => invoice.PeriodStartUtc).IsRequired(false);
        builder.Property(invoice => invoice.PeriodEndUtc).IsRequired(false);
        builder.Property(invoice => invoice.Purpose).HasConversion<int>().HasDefaultValue(InvoicePurpose.Usage);

        // Topups can recur within the same billing period.
        builder.HasIndex(invoice => new { invoice.TenantId, invoice.PeriodYear, invoice.PeriodMonth, invoice.Purpose })
            .HasDatabaseName("ux_invoices_tenant_period_purpose")
            .HasFilter("\"Purpose\" <> 2")
            .IsUnique();
    }
}
