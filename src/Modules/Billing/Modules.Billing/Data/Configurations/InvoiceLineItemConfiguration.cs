using System;
using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Billing.Data.Configurations;

public sealed class InvoiceLineItemConfiguration : IEntityTypeConfiguration<InvoiceLineItem>
{
    public void Configure(EntityTypeBuilder<InvoiceLineItem> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("InvoiceLineItems", "billing").HasKey(line => line.Id);
        builder.Ignore(line => line.DomainEvents);
        builder.Property(line => line.InvoiceId).IsRequired();
        builder.HasIndex(line => line.InvoiceId);

        builder.Property(line => line.Description).HasMaxLength(512).IsRequired();
        builder.Property(line => line.Kind).HasConversion<int>();
        builder.Property(line => line.Resource).HasConversion<int?>();
        builder.Property(line => line.Quantity).HasPrecision(18, 4);
        builder.Property(line => line.UnitPrice).HasPrecision(18, 4);
        builder.OwnsMoney(line => line.Amount, "Amount", "AmountCurrency");
    }
}
