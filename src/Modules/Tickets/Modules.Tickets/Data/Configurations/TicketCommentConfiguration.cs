using GhaylStack.Modules.Tickets.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Tickets.Data.Configurations;

public sealed class TicketCommentConfiguration : IEntityTypeConfiguration<TicketComment>
{
    public void Configure(EntityTypeBuilder<TicketComment> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("TicketComments", "tickets");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.Id).ValueGeneratedNever();
        builder.Property(row => row.Body).HasMaxLength(8192).IsRequired();
        builder.Property(row => row.DeletedBy).HasMaxLength(64);

        builder.HasIndex(row => row.TicketId);
        builder.HasIndex(row => row.IsDeleted);
    }
}
