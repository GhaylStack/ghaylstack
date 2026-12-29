using GhaylStack.Modules.Notifications.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Notifications.Data.Configurations;

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications", "notifications");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.UserId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.Type).HasMaxLength(64).IsRequired();
        builder.Property(row => row.Title).HasMaxLength(256).IsRequired();
        builder.Property(row => row.Body).HasMaxLength(1024);
        builder.Property(row => row.Link).HasMaxLength(512);
        builder.Property(row => row.Source).HasMaxLength(64).IsRequired();
        builder.Property(row => row.MetadataJson).HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.CreatedAtUtc).IsRequired();
        builder.Property(row => row.ReadAtUtc).IsRequired(false);

        builder.HasIndex(row => new { row.UserId, row.ReadAtUtc, row.CreatedAtUtc })
            .HasDatabaseName("IX_Notifications_User_Read_Created");
    }
}
