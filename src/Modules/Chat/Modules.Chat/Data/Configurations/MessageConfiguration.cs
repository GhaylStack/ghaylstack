using GhaylStack.Modules.Chat.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Chat.Data.Configurations;

public sealed class MessageConfiguration : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Messages", "chat");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.ChannelId).IsRequired();
        builder.Property(row => row.AuthorUserId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.Body).HasColumnType("text");
        builder.Property(row => row.ParentMessageId).IsRequired(false);
        builder.Property(row => row.ReplyCount).IsRequired();
        builder.Property(row => row.EditedAtUtc).IsRequired(false);
        builder.Property(row => row.DeletedAtUtc).IsRequired(false);
        builder.Property(row => row.CreatedAtUtc).IsRequired();
        builder.Property(row => row.IsPinned).IsRequired();
        builder.Property(row => row.PinnedByUserId).HasMaxLength(64);
        builder.Property(row => row.PinnedAtUtc).IsRequired(false);

        builder.HasOne<ChatChannel>()
            .WithMany()
            .HasForeignKey(row => row.ChannelId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasMany(row => row.Attachments)
            .WithOne()
            .HasForeignKey(attachment => attachment.MessageId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(row => row.Mentions)
            .WithOne()
            .HasForeignKey(mention => mention.MessageId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(row => row.Reactions)
            .WithOne()
            .HasForeignKey(reaction => reaction.MessageId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(row => row.Attachments).AutoInclude();
        builder.Navigation(row => row.Mentions).AutoInclude();
        builder.Navigation(row => row.Reactions).AutoInclude();

        builder.HasIndex(row => new { row.ChannelId, row.IsPinned })
            .HasFilter("\"IsPinned\" = true");
        builder.HasIndex(row => new { row.ChannelId, row.Id })
            .IsDescending(false, true);
        builder.HasIndex(row => row.ParentMessageId)
            .HasFilter("\"ParentMessageId\" IS NOT NULL");
    }
}
