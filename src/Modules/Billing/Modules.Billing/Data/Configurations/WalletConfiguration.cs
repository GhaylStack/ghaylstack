using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Billing.Data.Configurations;

public sealed class WalletConfiguration : IEntityTypeConfiguration<Wallet>
{
    public void Configure(EntityTypeBuilder<Wallet> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Wallets", "billing");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.Currency);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.TenantId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.Status).HasConversion<int>();

        builder.OwnsOne(row => row.Balance, money =>
        {
            money.Property(row => row.Amount).HasColumnName("Balance").HasPrecision(18, 4).IsRequired();
            money.Property(row => row.Currency).HasColumnName("Currency").HasMaxLength(8).IsRequired();
        });
        builder.Navigation(row => row.Balance).IsRequired();

        builder.HasMany(row => row.Transactions)
            .WithOne()
            .HasForeignKey(entry => entry.WalletId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(row => row.Transactions).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasIndex(row => row.TenantId)
            .IsUnique()
            .HasDatabaseName("ux_wallets_tenantid");
    }
}
