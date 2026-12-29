using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Billing.Data.Configurations;

public sealed class WalletTransactionConfiguration : IEntityTypeConfiguration<WalletTransaction>
{
    public void Configure(EntityTypeBuilder<WalletTransaction> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("WalletTransactions", "billing");
        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.TenantId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.Kind).HasConversion<int>();
        builder.Property(row => row.Description).HasMaxLength(256).IsRequired();
        builder.Property(row => row.ReferenceId).HasMaxLength(128);

        builder.OwnsOne(row => row.Amount, money =>
        {
            money.Property(row => row.Amount).HasColumnName("Amount").HasPrecision(18, 4).IsRequired();
            money.Property(row => row.Currency).HasColumnName("Currency").HasMaxLength(8).IsRequired();
        });
        builder.Navigation(row => row.Amount).IsRequired();

        builder.HasIndex(row => new { row.WalletId, row.CreatedAtUtc });
        builder.HasIndex(row => row.TenantId);
        builder.HasIndex(row => row.ReferenceId)
            .IsUnique()
            .HasFilter("\"Kind\" = 0")
            .HasDatabaseName("ux_wallet_transactions_topup_reference");
    }
}
