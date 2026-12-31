using System;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Identity.EntityFrameworkCore;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Identity.Data;

public class IdentityDbContext : MultiTenantIdentityDbContext<
    GhaylUser,
    GhaylRole,
    string,
    IdentityUserClaim<string>,
    IdentityUserRole<string>,
    IdentityUserLogin<string>,
    GhaylRoleClaim,
    IdentityUserToken<string>,
    IdentityUserPasskey<string>>
{
    private readonly DatabaseOptions _database;
    private readonly bool _isDevelopment;

    public IdentityDbContext(
        IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
        DbContextOptions<IdentityDbContext> options,
        IOptions<DatabaseOptions> settings,
        IHostEnvironment environment)
        : base(multiTenantContextAccessor ?? throw new ArgumentNullException(nameof(multiTenantContextAccessor)), options)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(environment);

        _database = settings.Value;
        _isDevelopment = environment.IsDevelopment();
    }

    public DbSet<PasswordHistory> PasswordHistories => Set<PasswordHistory>();
    public DbSet<UserSession> UserSessions => Set<UserSession>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<GroupRole> GroupRoles => Set<GroupRole>();
    public DbSet<UserGroup> UserGroups => Set<UserGroup>();

    // Grants span the store. Callers must constrain each query to the authorized actor.
    public DbSet<ImpersonationGrant> ImpersonationGrants => Set<ImpersonationGrant>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        base.OnConfiguring(optionsBuilder);

        if (TenantInfo is AppTenantInfo tenant)
        {
            ApplyDedicatedConnection(optionsBuilder, tenant.ConnectionString);
        }
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.OnModelCreating(builder);
        MapIdentityFeatures(builder);
    }

    private void ApplyDedicatedConnection(DbContextOptionsBuilder builder, string? connection)
    {
        if (string.IsNullOrWhiteSpace(connection))
        {
            return;
        }

        builder.ConfigureGhaylDatabase(
            _database.Provider,
            connection,
            _database.MigrationsAssembly,
            _isDevelopment);
    }

    private static void MapIdentityFeatures(ModelBuilder model)
    {
        // Assemble all feature mappings before deciding which entities still need isolation.
        model.ApplyConfigurationsFromAssembly(typeof(IdentityDbContext).Assembly)
            .ApplyTenantIsolationByDefault();
    }
}
