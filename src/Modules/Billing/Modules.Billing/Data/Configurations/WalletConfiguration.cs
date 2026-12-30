using System;
using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Billing.Data.Configurations;

public sealed class WalletConfiguration : IEntityTypeConfiguration<Wallet>
{
    public void Configure(EntityTypeBuilder<Wallet> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Wallets", "billing").HasKey(wallet => wallet.Id);
        builder.Ignore(wallet => wallet.DomainEvents);
        builder.Property(wallet => wallet.TenantId).HasMaxLength(64).IsRequired();
        builder.HasIndex(wallet => wallet.TenantId).HasDatabaseName("ux_wallets_tenantid").IsUnique();

        builder.Property(wallet => wallet.Status).HasConversion<int>();
        builder.Ignore(wallet => wallet.Currency);
        builder.OwnsMoney(wallet => wallet.Balance, "Balance");
        builder.HasEntryCollection(wallet => wallet.Transactions, entry => entry.WalletId);
    }
}
