using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Billing.Data.Configurations;

public sealed class InvoiceLineItemConfiguration : IEntityTypeConfiguration<InvoiceLineItem>
{
    public void Configure(EntityTypeBuilder<InvoiceLineItem> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("InvoiceLineItems", "billing");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.InvoiceId).IsRequired();
        builder.Property(row => row.Kind).HasConversion<int>();
        builder.Property(row => row.Resource).HasConversion<int?>();
        builder.Property(row => row.Description).HasMaxLength(512).IsRequired();
        builder.Property(row => row.Quantity).HasPrecision(18, 4);
        builder.Property(row => row.UnitPrice).HasPrecision(18, 4);

        builder.OwnsOne(row => row.Amount, money =>
        {
            money.Property(row => row.Amount).HasColumnName("Amount").HasPrecision(18, 4).IsRequired();
            money.Property(row => row.Currency).HasColumnName("AmountCurrency").HasMaxLength(8).IsRequired();
        });
        builder.Navigation(row => row.Amount).IsRequired();

        builder.HasIndex(row => row.InvoiceId);
    }
}
