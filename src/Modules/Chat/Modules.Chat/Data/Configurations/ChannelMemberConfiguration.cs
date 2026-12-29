using GhaylStack.Modules.Chat.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Chat.Data.Configurations;

public sealed class ChannelMemberConfiguration : IEntityTypeConfiguration<ChannelMember>
{
    public void Configure(EntityTypeBuilder<ChannelMember> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("ChannelMembers", "chat");
        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.ChannelId).IsRequired();
        builder.Property(row => row.UserId).HasMaxLength(64).IsRequired();
        builder.Property(row => row.Role).HasConversion<int>().IsRequired();
        builder.Property(row => row.JoinedAtUtc).IsRequired();
        builder.Property(row => row.LastReadMessageId).IsRequired(false);

        builder.HasIndex(row => new { row.UserId, row.ChannelId })
            .IsUnique();
        builder.HasIndex(row => row.UserId);
    }
}
