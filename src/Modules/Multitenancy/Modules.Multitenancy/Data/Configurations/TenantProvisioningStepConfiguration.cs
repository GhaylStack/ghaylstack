using GhaylStack.Modules.Multitenancy.Provisioning;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Multitenancy.Data.Configurations;

public class TenantProvisioningStepConfiguration : IEntityTypeConfiguration<TenantProvisioningStep>
{
    public void Configure(EntityTypeBuilder<TenantProvisioningStep> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable(nameof(TenantDbContext.TenantProvisioningSteps), TenantDbContext.Schema);
    }
}
