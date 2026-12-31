// Test-only contract for a disposable fresh installation. Keep the supported suite independent.
using System.Reflection;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace GhaylStack.Identity.Tests.Acceptance;

public sealed class IdentityMetadataContractTests
{
    [Fact]
    public void Stored_name_is_a_single_class_declaration_and_never_inherited()
    {
        var usage = typeof(StoredNameAttribute).GetCustomAttribute<AttributeUsageAttribute>();
        Assert.NotNull(usage);
        Assert.Equal(AttributeTargets.Class, usage.ValidOn);
        Assert.False(usage.AllowMultiple);
        Assert.False(usage.Inherited);
        Assert.True(typeof(StoredNameAttribute).IsSealed);
        Assert.False(typeof(StoredNameAttribute).GetProperty(nameof(StoredNameAttribute.Name))!.CanWrite);

        var root = new DirectoryEntry(1);
        DirectoryEntry local = new LocalEntry(2);
        DirectoryEntry alternate = new AlternateEntry(3);
        var plain = new PlainEntry(4);
        Assert.Equal("Directory.v2/MiXeD-Case", StoredNameAttribute.For(root.GetType()));
        Assert.Equal("LocalEntry", StoredNameAttribute.For(local.GetType()));
        Assert.Equal("directory:Alternate_07", StoredNameAttribute.For(alternate.GetType()));
        Assert.Equal("PlainEntry", StoredNameAttribute.For(plain.GetType()));
        Assert.Equal("Directory.v2/MiXeD-Case", StoredNameAttribute.For(root.GetType()));
        Assert.Throws<ArgumentNullException>("type", () => StoredNameAttribute.For(null!));
    }

    [Fact]
    public void Identity_lookup_preserves_each_distinct_public_declaration()
    {
        var aliases = new HashSet<string>(StringComparer.Ordinal);
        (Type Model, string Name)[] declarations =
        [
            (typeof(GhaylUser), "GhaylUser"),
            (typeof(GhaylRole), "GhaylRole"),
            (typeof(GhaylRoleClaim), "GhaylRoleClaim")
        ];
        foreach (var (type, expected) in declarations)
        {
            var declaration = Assert.Single(type.CustomAttributes,
                a => a.AttributeType == typeof(StoredNameAttribute));
            var literal = Assert.IsType<string>(Assert.Single(declaration.ConstructorArguments).Value);
            var attribute = Assert.Single(type.GetCustomAttributes<StoredNameAttribute>(inherit: false));

            Assert.False(string.IsNullOrWhiteSpace(literal));
            Assert.Equal(expected, literal);
            Assert.Equal(type.Name, literal);
            Assert.True(aliases.Add(literal));
            Assert.Equal(literal, attribute.Name);
            Assert.Equal(literal, StoredNameAttribute.For(type));
        }
    }

    [Theory]
    [InlineData(typeof(GhaylUser), typeof(IdentityUser), "Users", typeof(string))]
    [InlineData(typeof(GhaylRole), typeof(IdentityRole), "Roles", typeof(string))]
    [InlineData(typeof(GhaylRoleClaim), typeof(IdentityRoleClaim<string>), "RoleClaims", typeof(int))]
    public void Relational_identity_is_independent_of_the_stored_alias(
        Type clrType, Type baseType, string table, Type keyType)
    {
        ArgumentNullException.ThrowIfNull(baseType);
        using var db = CreateContext();
        var entity = db.Model.FindEntityType(clrType);
        Assert.NotNull(entity);
        Assert.Equal(clrType, entity.ClrType);
        Assert.True(baseType.IsAssignableFrom(entity.ClrType));
        Assert.Equal("identity", entity.GetSchema());
        Assert.Equal(table, entity.GetTableName());
        Assert.NotEqual(table, StoredNameAttribute.For(entity.ClrType));
        Assert.Null(entity.GetDiscriminatorPropertyName());
        Assert.NotNull(entity.FindProperty("TenantId"));
        var primaryKey = entity.FindPrimaryKey();
        Assert.NotNull(primaryKey);
        var key = Assert.Single(primaryKey.Properties);
        Assert.Equal("Id", key.Name);
        Assert.Equal(keyType, key.ClrType);
    }

    [Fact]
    public void Role_claim_keeps_the_string_role_reference_and_initialized_author()
    {
        using var db = CreateContext();
        var entity = db.Model.FindEntityType(typeof(GhaylRoleClaim));
        Assert.NotNull(entity);
        Assert.Equal(typeof(string), entity.FindProperty("RoleId")?.ClrType);

        var created = new DateTimeOffset(2025, 2, 3, 4, 5, 6, TimeSpan.Zero);
        var claim = new GhaylRoleClaim { RoleId = "role-7", CreatedBy = "operator-8", CreatedOn = created };
        Assert.Equal("role-7", claim.RoleId);
        Assert.Equal("operator-8", claim.CreatedBy);
        Assert.Equal(created, claim.CreatedOn);
    }

    [Fact]
    public void Role_constructor_validates_and_normalizes_the_business_name()
    {
        Assert.Throws<ArgumentNullException>("name", () => new GhaylRole(null!));
        var role = new GhaylRole("identity.Éditor");
        Assert.Equal("identity.Éditor", role.Name);
        Assert.Equal("IDENTITY.ÉDITOR", role.NormalizedName);
        Assert.Null(role.Description);
        Assert.Equal("Review access", new GhaylRole("reviewer", "Review access").Description);
    }

    private static IdentityDbContext CreateContext()
    {
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.TenantInfo.Returns(new AppTenantInfo("tenant-8", "tenant-8", "Test tenant"));
        var options = new DbContextOptionsBuilder<IdentityDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;
        var settings = Options.Create(new DatabaseOptions { Provider = "SQLITE" });
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(Environments.Production);
        return new IdentityDbContext(accessor, options, settings, environment);
    }

    [StoredName("Directory.v2/MiXeD-Case")]
    private record DirectoryEntry(int Id);

    private sealed record LocalEntry(int Id) : DirectoryEntry(Id);

    [StoredName("directory:Alternate_07")]
    private sealed record AlternateEntry(int Id) : DirectoryEntry(Id);

    private sealed record PlainEntry(int Id);
}
