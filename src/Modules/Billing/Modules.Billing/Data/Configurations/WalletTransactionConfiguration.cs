using System;
using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Billing.Data.Configurations;

public sealed class WalletTransactionConfiguration : IEntityTypeConfiguration<WalletTransaction>
{
    public void Configure(EntityTypeBuilder<WalletTransaction> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("WalletTransactions", "billing").HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedNever();
        builder.Property(entry => entry.TenantId).HasMaxLength(64).IsRequired();
        builder.HasIndex(entry => entry.TenantId);
        builder.HasIndex(entry => new { entry.WalletId, entry.CreatedAtUtc });

        builder.OwnsMoney(entry => entry.Amount, "Amount");
        builder.Property(entry => entry.Description).HasMaxLength(256).IsRequired();
        builder.Property(entry => entry.Kind).HasConversion<int>();
        builder.Property(entry => entry.ReferenceId).HasMaxLength(128).IsRequired(false);

        // A topup reference identifies one credit across the entire ledger.
        builder.HasIndex(entry => entry.ReferenceId)
            .HasDatabaseName("ux_wallet_transactions_topup_reference")
            .HasFilter("\"Kind\" = 0")
            .IsUnique();
    }
}
