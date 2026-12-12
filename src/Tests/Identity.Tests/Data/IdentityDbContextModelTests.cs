using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Identity.Tests.Data;

public class IdentityDbContextModelTests
{
    private static IdentityDbContext CreateContext()
    {
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(new AppTenantInfo()));

        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseNpgsql("Host=arch;Database=arch;Username=arch;Password=arch")
            .Options;

        var settings = Options.Create(new DatabaseOptions
        {
            Provider = "postgresql",
            ConnectionString = string.Empty,
            MigrationsAssembly = "GhaylStack.Migrations.PostgreSQL",
        });

        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns("Production");

        return new IdentityDbContext(accessor, options, settings, environment);
    }

    [Theory]
    [InlineData(typeof(GhaylUser), "Users", "Id")]
    [InlineData(typeof(GhaylRole), "Roles", "Id")]
    [InlineData(typeof(GhaylRoleClaim), "RoleClaims", "Id")]
    [InlineData(typeof(GroupRole), "GroupRoles", "GroupId,RoleId")]
    [InlineData(typeof(UserGroup), "UserGroups", "UserId,GroupId")]
    public void Existing_Identity_Rows_Keep_Their_Relational_Mapping(Type type, string table, string key)
    {
        using var context = CreateContext();
        var entity = context.Model.FindEntityType(type);
        entity.ShouldNotBeNull();
        entity.GetSchema().ShouldBe("identity");
        entity.GetTableName().ShouldBe(table);
        entity.FindDiscriminatorProperty().ShouldBeNull();
        entity.FindProperty("TenantId").ShouldNotBeNull();
        var primaryKey = entity.FindPrimaryKey();
        primaryKey.ShouldNotBeNull();
        string.Join(',', primaryKey.Properties.Select(p => p.Name)).ShouldBe(key);
    }

    [Fact]
    public void Group_Roles_And_Unique_Grants_Still_Reference_The_Same_Role()
    {
        using var context = CreateContext();
        var role = context.Model.FindEntityType(typeof(GhaylRole))!;
        var membership = context.Model.FindEntityType(typeof(GroupRole))!;
        membership.FindNavigation(nameof(GroupRole.Role))!.TargetEntityType.ShouldBeSameAs(role);

        var claims = context.Model.FindEntityType(typeof(GhaylRoleClaim))!;
        claims.GetForeignKeys().ShouldContain(fk => fk.PrincipalEntityType == role);
        var grant = claims.GetIndexes().Single(index =>
            index.GetDatabaseName() == "IX_RoleClaims_RoleId_ClaimType_ClaimValue");
        grant.IsUnique.ShouldBeTrue();
        grant.Properties.Select(p => p.Name).ShouldBe(new[] { "RoleId", "ClaimType", "ClaimValue" });
    }

    // User.Locale holds a BCP-47 tag, which is short and bounded. Unbounded `text`
    // invites arbitrary input at the storage layer for a value the write boundary
    // already restricts to SupportedCultures.Tags. 10 covers the longest form the
    // platform could offer (language-script-region, e.g. zh-Hant-TW).
    [Fact]
    public void User_Locale_Is_Bounded_To_A_Bcp47_Tag_Length()
    {
        using var context = CreateContext();

        var locale = context.Model.FindEntityType(typeof(GhaylUser))?.FindProperty(nameof(GhaylUser.Locale));

        locale.ShouldNotBeNull();
        locale.GetMaxLength().ShouldBe(
            10,
            "an unbounded locale column accepts arbitrary input for a value that is always a short BCP-47 tag");
    }
}
