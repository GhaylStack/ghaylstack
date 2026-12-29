using GhaylStack.Modules.Multitenancy.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Multitenancy.Data.Configurations;

public class TenantThemeConfiguration : IEntityTypeConfiguration<TenantTheme>
{
    public void Configure(EntityTypeBuilder<TenantTheme> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("TenantThemes", "tenant");
        builder.HasKey(row => row.Id);

        builder.Property(row => row.TenantId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.PrimaryColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.SecondaryColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.TertiaryColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.BackgroundColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.SurfaceColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.ErrorColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.WarningColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.SuccessColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.InfoColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.DarkPrimaryColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.DarkSecondaryColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.DarkTertiaryColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.DarkBackgroundColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.DarkSurfaceColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.DarkErrorColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.DarkWarningColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.DarkSuccessColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.DarkInfoColor).HasMaxLength(9).IsRequired();
        builder.Property(row => row.LogoUrl).HasMaxLength(2048);
        builder.Property(row => row.LogoDarkUrl).HasMaxLength(2048);
        builder.Property(row => row.FaviconUrl).HasMaxLength(2048);
        builder.Property(row => row.FontFamily).HasMaxLength(200).IsRequired();
        builder.Property(row => row.HeadingFontFamily).HasMaxLength(200).IsRequired();
        builder.Property(row => row.FontSizeBase).IsRequired();
        builder.Property(row => row.LineHeightBase).IsRequired();
        builder.Property(row => row.BorderRadius).HasMaxLength(20).IsRequired();
        builder.Property(row => row.DefaultElevation).IsRequired();
        builder.Property(row => row.IsDefault).IsRequired();
        builder.Property(row => row.CreatedOnUtc).IsRequired();
        builder.Property(row => row.CreatedBy).HasMaxLength(256);
        builder.Property(row => row.LastModifiedBy).HasMaxLength(256);

        builder.HasIndex(row => row.TenantId)
            .IsUnique();
    }
}
