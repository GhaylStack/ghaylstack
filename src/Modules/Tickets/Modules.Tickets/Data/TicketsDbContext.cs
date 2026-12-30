using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Persistence.Context;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Tickets.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Tickets.Data;

public sealed class TicketsDbContext : BaseDbContext
{
    public const string Schema = "tickets";

    public TicketsDbContext(
        IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
        DbContextOptions<TicketsDbContext> options,
        IOptions<DatabaseOptions> settings,
        IHostEnvironment environment) : base(multiTenantContextAccessor, options, settings, environment) { }

    public DbSet<SlaPolicy> SlaPolicies => Set<SlaPolicy>();
    public DbSet<SlaTarget> SlaTargets => Set<SlaTarget>();
    public DbSet<SlaHistory> SlaHistory => Set<SlaHistory>();
    public DbSet<Ticket> Tickets => Set<Ticket>();
    public DbSet<TicketComment> TicketComments => Set<TicketComment>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TicketsDbContext).Assembly);
        var policies = modelBuilder.Entity<SlaPolicy>();
        policies.HasIndex(p => new { p.TenantId, p.Category, p.Priority, p.Version }).IsUnique();
        policies.HasIndex(p => new { p.TenantId, p.Category, p.Priority }).IsUnique().HasFilter("\"Current\"");
        policies.Property(p => p.Category).HasMaxLength(80);
        policies.Property(p => p.Name).HasMaxLength(160);
        var tickets = modelBuilder.Entity<Ticket>();
        tickets.Property(t => t.Category).HasMaxLength(80);
        tickets.HasIndex(t => t.SlaUnitId);
        tickets.HasOne<SlaPolicy>().WithMany().HasForeignKey(t => t.SlaPolicyId).OnDelete(DeleteBehavior.Restrict);
        tickets.HasMany(t => t.SlaTargets).WithOne().HasForeignKey(t => t.TicketId);
        // The aggregate exposes live read-only views. Relationship fix-up must populate the lists.
        tickets.Navigation(t => t.Comments)
            .HasField("_comments")
            .UsePropertyAccessMode(PropertyAccessMode.Field);
        tickets.Navigation(t => t.SlaTargets)
            .HasField("_slaTargets")
            .UsePropertyAccessMode(PropertyAccessMode.Field)
            .AutoInclude();
        var targets = modelBuilder.Entity<SlaTarget>();
        targets.HasIndex(t => new { t.TenantId, t.TicketId, t.Kind }).IsUnique();
        targets.HasIndex(t => new { t.TenantId, t.NextCheckAtUtc });
        var history = modelBuilder.Entity<SlaHistory>();
        history.HasIndex(h => new { h.TenantId, h.TicketId, h.AtUtc });
        history.HasOne<Ticket>().WithMany().HasForeignKey(h => h.TicketId);

        // base.OnModelCreating runs LAST so BaseDbContext's auto-apply sees
        // fully-configured entities (including HasMany child types).
        base.OnModelCreating(modelBuilder);
    }
}
