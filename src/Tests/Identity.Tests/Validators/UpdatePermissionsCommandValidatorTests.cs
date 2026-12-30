using GhaylStack.Modules.Identity.Contracts.v1.Roles.UpdatePermissions;
using GhaylStack.Modules.Identity.Features.v1.Roles.UpdateRolePermissions;
using Shouldly;
using Xunit;

namespace Identity.Tests.Validators;

public sealed class UpdatePermissionsCommandValidatorTests
{
    private readonly UpdatePermissionsCommandValidator _validator = new();

    private static UpdatePermissionsCommand ForRole(string roleId, List<string> permissions) =>
        new() { RoleId = roleId, Permissions = permissions };

    [Fact]
    public void RoleId_Should_Pass_When_Valid()
    {
        var result = _validator.Validate(ForRole("admin-role", ["read", "write"]));

        result.Errors.ShouldNotContain(error => error.PropertyName == "RoleId");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void RoleId_Should_Fail_When_Empty(string? roleId)
    {
        var result = _validator.Validate(ForRole(roleId!, ["read"]));

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(error => error.PropertyName == "RoleId");
    }

    [Fact]
    public void Permissions_Should_Pass_When_ValidList()
    {
        var command = ForRole("admin-role", ["Users.View", "Users.Create", "Users.Update"]);

        var result = _validator.Validate(command);

        result.Errors.ShouldNotContain(error => error.PropertyName == "Permissions");
    }

    [Fact]
    public void Permissions_Should_Pass_When_EmptyList()
    {
        var result = _validator.Validate(ForRole("admin-role", []));

        result.Errors.ShouldNotContain(error => error.PropertyName == "Permissions");
    }

    [Fact]
    public void Permissions_Should_Fail_When_Null()
    {
        var result = _validator.Validate(ForRole("admin-role", null!));

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(error => error.PropertyName == "Permissions");
    }

    [Fact]
    public void Validate_Should_Pass_When_AllFieldsValid()
    {
        var command = ForRole("manager-role", ["Reports.View", "Reports.Export", "Dashboard.View"]);

        var result = _validator.Validate(command);

        result.IsValid.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
    }

    [Fact]
    public void Validate_Should_Fail_When_AllFieldsInvalid()
    {
        var result = _validator.Validate(ForRole("", null!));

        result.IsValid.ShouldBeFalse();
        result.Errors.Count.ShouldBe(2);
    }

    [Fact]
    public void Validate_Should_Pass_WithSinglePermission()
    {
        var result = _validator.Validate(ForRole("basic-role", ["Dashboard.View"]));

        result.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void Validate_Should_Pass_WithManyPermissions()
    {
        var permissions = Enumerable.Range(1, 50).Select(i => $"Permission.{i}").ToList();

        var result = _validator.Validate(ForRole("super-admin", permissions));

        result.IsValid.ShouldBeTrue();
    }
}
