using Finbuckle.MultiTenant.EntityFrameworkCore;
using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GhaylStack.Modules.Identity.Data;

file static class IdentityTable
{
    public static MultiTenantEntityTypeBuilder Map<TEntity>(EntityTypeBuilder<TEntity> builder, string tableName)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.ToTable(tableName, IdentityModuleConstants.SchemaName);
        return builder.IsMultiTenant();
    }
}

public class ApplicationUserConfig : IEntityTypeConfiguration<GhaylUser>
{
    public void Configure(EntityTypeBuilder<GhaylUser> builder)
    {
        IdentityTable.Map(builder, "Users");
        builder.Property(user => user.Locale).HasMaxLength(10);
        builder.Property(user => user.ObjectId).HasMaxLength(256);
    }
}

public class ApplicationRoleConfig : IEntityTypeConfiguration<GhaylRole>
{
    public void Configure(EntityTypeBuilder<GhaylRole> builder) =>
        IdentityTable.Map(builder, "Roles").AdjustUniqueIndexes();
}

public class ApplicationRoleClaimConfig : IEntityTypeConfiguration<GhaylRoleClaim>
{
    public void Configure(EntityTypeBuilder<GhaylRoleClaim> builder)
    {
        IdentityTable.Map(builder, "RoleClaims");

        // The seeder classifies duplicate claims by this exact database index name.
        builder.HasIndex(claim => new { claim.RoleId, claim.ClaimType, claim.ClaimValue })
            .HasDatabaseName(RoleClaimUniqueness.IndexName)
            .IsUnique();
    }
}

public class IdentityUserRoleConfig : IEntityTypeConfiguration<IdentityUserRole<string>>
{
    public void Configure(EntityTypeBuilder<IdentityUserRole<string>> builder) =>
        IdentityTable.Map(builder, "UserRoles");
}

public class IdentityUserClaimConfig : IEntityTypeConfiguration<IdentityUserClaim<string>>
{
    public void Configure(EntityTypeBuilder<IdentityUserClaim<string>> builder) =>
        IdentityTable.Map(builder, "UserClaims");
}

public class IdentityUserLoginConfig : IEntityTypeConfiguration<IdentityUserLogin<string>>
{
    public void Configure(EntityTypeBuilder<IdentityUserLogin<string>> builder) =>
        IdentityTable.Map(builder, "UserLogins");
}

public class IdentityUserTokenConfig : IEntityTypeConfiguration<IdentityUserToken<string>>
{
    public void Configure(EntityTypeBuilder<IdentityUserToken<string>> builder) =>
        IdentityTable.Map(builder, "UserTokens");
}
