using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.EntityFrameworkCore;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Persistence.Context;

public class BaseDbContext : MultiTenantDbContext
{
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenants;
    private readonly IOptions<DatabaseOptions> _settings;
    private readonly IHostEnvironment _environment;

    public BaseDbContext(
        IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor, DbContextOptions options,
        IOptions<DatabaseOptions> settings, IHostEnvironment environment)
        : base(multiTenantContextAccessor, options)
    {
        _tenants = multiTenantContextAccessor;
        _settings = settings;
        _environment = environment;
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        base.OnConfiguring(optionsBuilder);

        var target = _tenants.MultiTenantContext.TenantInfo?.ConnectionString;
        if (string.IsNullOrWhiteSpace(target))
        {
            return;
        }

        var settings = _settings.Value;
        var development = _environment.IsDevelopment();
        var application = optionsBuilder.Options.FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider;
        if (application is null)
        {
            // Standalone design-time contexts have no scope to own a shared connection.
            optionsBuilder.ConfigureGhaylDatabase(settings.Provider, target, settings.MigrationsAssembly, development);
            return;
        }

        var connections = application.GetRequiredService<IScopedDbConnectionProvider>();
        optionsBuilder.ConfigureGhaylDatabase(settings.Provider,
            connections.GetConnection(settings.Provider, target), settings.MigrationsAssembly, development);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        modelBuilder.AppendGlobalQueryFilter(
            QueryFilters.SoftDelete,
            static (ISoftDeletable row) => !row.IsDeleted);

        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyTenantIsolationByDefault();
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TenantNotSetMode = TenantNotSetMode.Overwrite;
        return base.SaveChangesAsync(cancellationToken);
    }
}
