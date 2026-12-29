using GhaylStack.Modules.Chat.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Chat.Data.Configurations;

public sealed class MessageMentionConfiguration : IEntityTypeConfiguration<MessageMention>
{
    public void Configure(EntityTypeBuilder<MessageMention> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("MessageMentions", "chat");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.MessageId).IsRequired();
        builder.Property(row => row.MentionedUserId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.StartIndex).IsRequired();
        builder.Property(row => row.Length).IsRequired();

        builder.HasIndex(row => row.MentionedUserId);
        builder.HasIndex(row => row.MessageId);
    }
}
