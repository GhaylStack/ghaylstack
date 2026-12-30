using GhaylStack.Modules.Identity.Contracts.v1.Roles.UpsertRole;
using GhaylStack.Modules.Identity.Features.v1.Roles.UpsertRole;
using Identity.Tests.Support;
using Shouldly;
using Xunit;

namespace Identity.Tests.Validators;

public sealed class UpsertRoleCommandValidatorTests
{
    private const string RoleId = "role-1";
    private readonly UpsertRoleCommandValidator _validator = new(SharedResourcesLocalizerFactory.Create());

    [Fact]
    public void Name_Should_Pass_When_Valid()
    {
        var role = new UpsertRoleCommand { Id = RoleId, Name = "Admin" };

        _validator.Validate(role).Errors.ShouldNotContain(error => error.PropertyName == nameof(UpsertRoleCommand.Name));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void Name_Should_Fail_When_Empty(string? name)
    {
        // The null row deliberately violates the declared type to exercise required-name validation.
        var role = new UpsertRoleCommand { Id = RoleId, Name = name! };
        var result = _validator.Validate(role);

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(error => error.PropertyName == nameof(UpsertRoleCommand.Name));
    }

    [Fact]
    public void Name_Should_Have_CorrectErrorMessage()
    {
        var role = new UpsertRoleCommand { Id = RoleId, Name = "" };

        _validator.Validate(role).Errors.ShouldContain(error =>
            error.PropertyName == nameof(UpsertRoleCommand.Name) && error.ErrorMessage == "Role name is required.");
    }

    [Fact]
    public void Validate_Should_Pass_When_NameProvided()
    {
        var role = new UpsertRoleCommand
        {
            Id = RoleId,
            Name = "Manager",
            Description = "Manager role with elevated permissions"
        };
        var result = _validator.Validate(role);

        result.IsValid.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
    }

    [Fact]
    public void Validate_Should_Pass_When_DescriptionIsNull()
    {
        var role = new UpsertRoleCommand { Id = RoleId, Name = "User", Description = null };

        _validator.Validate(role).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Super Admin")]
    [InlineData("Read-Only User")]
    [InlineData("API_Access")]
    public void Validate_Should_Pass_ForVariousRoleNames(string roleName)
    {
        var role = new UpsertRoleCommand { Id = RoleId, Name = roleName };

        _validator.Validate(role).IsValid.ShouldBeTrue();
    }
}
