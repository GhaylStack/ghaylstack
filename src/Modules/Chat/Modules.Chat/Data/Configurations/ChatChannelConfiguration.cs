using GhaylStack.Modules.Chat.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Chat.Data.Configurations;

public sealed class ChatChannelConfiguration : IEntityTypeConfiguration<ChatChannel>
{
    public void Configure(EntityTypeBuilder<ChatChannel> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Channels", "chat");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.Type).HasConversion<int>().IsRequired();
        builder.Property(row => row.Name).HasMaxLength(200);
        builder.Property(row => row.Slug).HasMaxLength(220);
        builder.Property(row => row.Description).HasMaxLength(2000);
        builder.Property(row => row.IsPrivate).IsRequired();
        builder.Property(row => row.DirectKey).HasMaxLength(80);
        builder.Property(row => row.CreatedByUserId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.CreatedAtUtc).IsRequired();
        builder.Property(row => row.UpdatedAtUtc).IsRequired(false);
        builder.Property(row => row.LastMessageAtUtc).IsRequired(false);
        builder.Property(row => row.IsDeleted).IsRequired();
        builder.Property(row => row.DeletedBy).HasMaxLength(64);

        builder.HasMany(row => row.Members)
            .WithOne()
            .HasForeignKey(member => member.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(row => row.Members).AutoInclude();

        builder.HasIndex(row => row.Slug)
            .IsUnique()
            .HasFilter("\"Slug\" IS NOT NULL AND \"IsDeleted\" = FALSE");
        builder.HasIndex(row => row.DirectKey)
            .IsUnique()
            .HasFilter("\"Type\" = 0 AND \"IsDeleted\" = FALSE");
        builder.HasIndex(row => row.IsDeleted);
    }
}
