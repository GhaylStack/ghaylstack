using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using GhaylStack.Modules.Webhooks.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Webhooks.Data;

public sealed class WebhookDeliveryConfiguration : IEntityTypeConfiguration<WebhookDelivery>
{
    public void Configure(EntityTypeBuilder<WebhookDelivery> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("Deliveries", WebhookDbContext.Schema);
        builder.IsMultiTenant();
        builder.HasKey(row => row.Id);
        builder.Property(row => row.EventType).IsRequired().HasMaxLength(256);
        builder.Property(row => row.PayloadJson).IsRequired();
        builder.Property(row => row.ErrorMessage).HasMaxLength(4096);
        builder.HasIndex(row => row.SubscriptionId);
        builder.HasIndex(row => row.AttemptedAtUtc);
    }
}
