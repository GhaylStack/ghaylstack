using Finbuckle.MultiTenant.EntityFrameworkCore.Stores;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy.Domain;
using GhaylStack.Modules.Multitenancy.Provisioning;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Multitenancy.Data;

/// <summary>Platform catalog. Authorization is required before accessing any tenant record.</summary>
public class TenantDbContext(DbContextOptions<TenantDbContext> options)
    : EFCoreStoreDbContext<AppTenantInfo>(options)
{
    public const string Schema = "tenant";

    public DbSet<TenantProvisioning> TenantProvisionings => Set<TenantProvisioning>();
    public DbSet<TenantProvisioningStep> TenantProvisioningSteps => Set<TenantProvisioningStep>();
    public DbSet<TenantTheme> TenantThemes => Set<TenantTheme>();
    public DbSet<TenantExpiryNotice> TenantExpiryNotices => Set<TenantExpiryNotice>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TenantDbContext).Assembly);
    }
}
