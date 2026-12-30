using System;
using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Billing.Data.Configurations;

public sealed class TopupRequestConfiguration : IEntityTypeConfiguration<TopupRequest>
{
    public void Configure(EntityTypeBuilder<TopupRequest> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.ToTable("TopupRequests", "billing").HasKey(request => request.Id);
        builder.Ignore(request => request.DomainEvents);
        builder.Property(request => request.TenantId).HasMaxLength(64).IsRequired();
        builder.Property(request => request.Status).HasConversion<int>();
        builder.HasIndex(request => new { request.TenantId, request.Status });

        builder.OwnsMoney(request => request.Amount, "Amount");
        builder.Property(request => request.RequestedBy).HasMaxLength(64).IsRequired(false);
        builder.Property(request => request.Note).HasMaxLength(512).IsRequired(false);
        builder.Property(request => request.DecisionNote).HasMaxLength(512).IsRequired(false);
        builder.Property(request => request.InvoiceId).IsRequired(false);
        builder.HasIndex(request => request.InvoiceId);
    }
}
