using GhaylStack.Modules.Files.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Files.Data.Configurations;

public sealed class FileAssetConfiguration : IEntityTypeConfiguration<FileAsset>
{
    public void Configure(EntityTypeBuilder<FileAsset> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("FileAssets", FilesDbContext.Schema);
        builder.HasKey(asset => asset.Id);
        builder.Ignore(asset => asset.DomainEvents);

        builder.Property(asset => asset.OwnerType).IsRequired().HasMaxLength(64);
        builder.Property(asset => asset.OwnerId).IsRequired(false);
        builder.Property(asset => asset.FileName).IsRequired().HasMaxLength(260);
        builder.Property(asset => asset.OriginalFileName).IsRequired().HasMaxLength(260);
        builder.Property(asset => asset.ContentType).IsRequired().HasMaxLength(128);
        builder.Property(asset => asset.SizeBytes).IsRequired();
        builder.Property(asset => asset.StorageKey).IsRequired().HasMaxLength(512);
        builder.Property(asset => asset.Visibility).HasConversion<int>().IsRequired();
        builder.Property(asset => asset.Status).HasConversion<int>().IsRequired();
        builder.Property(asset => asset.ScanStatus).HasConversion<int>().IsRequired();
        builder.Property(asset => asset.UploadDeadline).IsRequired(false);
        builder.Property(asset => asset.CreatedByUserId).IsRequired().HasMaxLength(64);
        builder.Property(asset => asset.CreatedAtUtc).IsRequired();
        builder.Property(asset => asset.UpdatedAtUtc).IsRequired(false);
        builder.Property(asset => asset.IsDeleted).IsRequired();
        builder.Property(asset => asset.DeletedOnUtc).IsRequired(false);
        builder.Property(asset => asset.DeletedBy).IsRequired(false).HasMaxLength(64);

        builder.HasIndex(asset => new { asset.OwnerType, asset.OwnerId }).HasDatabaseName("IX_FileAsset_Owner");
        builder.HasIndex(asset => asset.Status).HasDatabaseName("IX_FileAsset_Status");
        builder.HasIndex(asset => new { asset.IsDeleted, asset.DeletedOnUtc }).HasDatabaseName("IX_FileAsset_Deletion");
        builder.HasIndex(asset => asset.StorageKey).IsUnique().HasDatabaseName("UX_FileAsset_StorageKey")
            .HasFilter("\"IsDeleted\" = FALSE");
        builder.HasIndex(asset => asset.Id).HasDatabaseName("IX_FileAsset_LegacyKey")
            .HasFilter("\"StorageKey\" NOT LIKE 'public/%' AND \"StorageKey\" NOT LIKE 'private/%' AND " +
                "\"Visibility\" = 0 AND \"Status\" = 1");
    }
}
