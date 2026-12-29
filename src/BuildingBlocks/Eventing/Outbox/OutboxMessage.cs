using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Eventing.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Framework.Eventing.Outbox;

public interface IOutboxStore : IOutboxWriter
{
    Task<IReadOnlyList<OutboxMessage>> ClaimBatchAsync(
        int batchSize, string claimedBy, TimeSpan lease, CancellationToken ct = default);
    Task MarkAsProcessedAsync(OutboxMessage message, CancellationToken ct = default);
    // Existing consumers use the named argument "error".
#pragma warning disable CA1716
    Task MarkAsFailedAsync(OutboxMessage message, string error, bool isDead, CancellationToken ct = default);
#pragma warning restore CA1716
    Task<IReadOnlyList<OutboxMessage>> GetDeadLetteredAsync(int max, CancellationToken ct = default);

    /// <summary>Null and empty selections both redrive all dead messages in the current database.</summary>
    Task<int> RedriveDeadLettersAsync(IReadOnlyCollection<Guid>? ids, CancellationToken ct = default);
}

public sealed class OutboxMessage : IGlobalEntity
{
    public Guid Id { get; set; }
    public DateTime CreatedOnUtc { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Payload { get; set; } = string.Empty;
    public string? TenantId { get; set; }
    public string? CorrelationId { get; set; }
    public DateTime? ProcessedOnUtc { get; set; }
    public int RetryCount { get; set; }
    public string? LastError { get; set; }
    public bool IsDead { get; set; }
    public DateTime? NextRetryAt { get; set; }
    public DateTime? ClaimedUntilUtc { get; set; }
    public string? ClaimedBy { get; set; }
}

public sealed class OutboxMessageConfiguration(string schema) : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("OutboxMessages", schema);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.CreatedOnUtc).IsRequired();
        builder.Property(x => x.Type).HasMaxLength(512).IsRequired();
        builder.Property(x => x.Payload).IsRequired();
        builder.Property(x => x.TenantId).HasMaxLength(64);
        builder.Property(x => x.CorrelationId).HasMaxLength(128);
        builder.Property(x => x.ClaimedBy).HasMaxLength(128);
        builder.HasIndex(x => new { x.IsDead, x.ProcessedOnUtc, x.ClaimedUntilUtc, x.CreatedOnUtc })
            .HasDatabaseName("IX_OutboxMessages_Pending");
    }
}
