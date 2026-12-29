using GhaylStack.Modules.Chat.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Chat.Data.Configurations;

public sealed class MessageAttachmentConfiguration : IEntityTypeConfiguration<MessageAttachment>
{
    public void Configure(EntityTypeBuilder<MessageAttachment> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("MessageAttachments", "chat");
        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.MessageId).IsRequired();
        builder.Property(row => row.Url).HasMaxLength(2048).IsRequired();
        builder.Property(row => row.ContentType).HasMaxLength(255).IsRequired();
        builder.Property(row => row.OriginalFileName).HasMaxLength(512).IsRequired();
        builder.Property(row => row.SizeBytes).IsRequired();

        builder.HasIndex(row => row.MessageId);
    }
}
