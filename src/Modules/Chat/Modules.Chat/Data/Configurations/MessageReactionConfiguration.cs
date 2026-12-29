using GhaylStack.Modules.Chat.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Chat.Data.Configurations;

public sealed class MessageReactionConfiguration : IEntityTypeConfiguration<MessageReaction>
{
    public void Configure(EntityTypeBuilder<MessageReaction> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("MessageReactions", "chat");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.MessageId).IsRequired();
        builder.Property(row => row.UserId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.Emoji).HasMaxLength(64).IsRequired();
        builder.Property(row => row.CreatedAtUtc).IsRequired();

        builder.HasIndex(row => new { row.MessageId, row.UserId, row.Emoji })
            .IsUnique()
            .HasDatabaseName("UX_MessageReactions_Message_User_Emoji");
    }
}
