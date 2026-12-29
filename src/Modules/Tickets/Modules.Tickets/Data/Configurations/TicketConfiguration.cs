using GhaylStack.Modules.Tickets.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Tickets.Data.Configurations;

public sealed class TicketConfiguration : IEntityTypeConfiguration<Ticket>
{
    public void Configure(EntityTypeBuilder<Ticket> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("Tickets", "tickets");
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.DomainEvents);

        builder.Property(row => row.Number).HasMaxLength(32).IsRequired();
        builder.Property(row => row.Title).HasMaxLength(160).IsRequired();
        builder.Property(row => row.Description).HasMaxLength(4096);
        builder.Property(row => row.ResolutionNote).HasMaxLength(4096);
        builder.Property(row => row.Status).HasConversion<string>().HasMaxLength(32);
        builder.Property(row => row.Priority).HasConversion<string>().HasMaxLength(16);
        builder.Property(row => row.DeletedBy).HasMaxLength(64);

        builder.HasMany(row => row.Comments)
            .WithOne()
            .HasForeignKey(comment => comment.TicketId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(row => row.Number)
            .IsUnique()
            .HasFilter("\"IsDeleted\" = false");
        builder.HasIndex(row => row.Status);
        builder.HasIndex(row => row.AssignedToUserId);
        builder.HasIndex(row => row.ReporterUserId);
        builder.HasIndex(row => row.IsDeleted);
    }
}
