using GhaylStack.Framework.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Framework.Eventing.Inbox;

public interface IInboxStore
{
    Task<bool> HasProcessedAsync(Guid eventId, string handlerName, CancellationToken ct = default);
    Task MarkProcessedAsync(
        Guid eventId, string handlerName, string? tenantId, string eventType, CancellationToken ct = default);
}

public sealed class InboxMessage : IGlobalEntity
{
    public Guid Id { get; set; }
    public string HandlerName { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public DateTime ProcessedOnUtc { get; set; }
    public string? TenantId { get; set; }
}

public sealed class InboxMessageConfiguration(string schema) : IEntityTypeConfiguration<InboxMessage>
{
    public void Configure(EntityTypeBuilder<InboxMessage> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("InboxMessages", schema);
        builder.HasKey(x => new { x.Id, x.HandlerName });
        builder.Property(x => x.HandlerName).HasMaxLength(256).IsRequired();
        builder.Property(x => x.EventType).HasMaxLength(512).IsRequired();
        builder.Property(x => x.ProcessedOnUtc).IsRequired();
        builder.Property(x => x.TenantId).HasMaxLength(64);
    }
}
