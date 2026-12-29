using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using GhaylStack.Modules.Webhooks.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Webhooks.Data;

public sealed class WebhookSubscriptionConfiguration : IEntityTypeConfiguration<WebhookSubscription>
{
    public void Configure(EntityTypeBuilder<WebhookSubscription> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable("Subscriptions", WebhookDbContext.Schema);
        builder.IsMultiTenant();
        builder.HasKey(row => row.Id);
        builder.Ignore(row => row.DomainEvents);
        builder.Property(row => row.Url).IsRequired().HasMaxLength(2048);
        builder.Property(row => row.EventsCsv).IsRequired().HasMaxLength(4096);
        builder.Property(row => row.ProtectedSecret).HasMaxLength(512);
        builder.HasIndex(row => row.IsActive);
    }
}
