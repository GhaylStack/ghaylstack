using GhaylStack.Modules.Identity.Contracts.v1.Groups.CreateGroup;
using GhaylStack.Modules.Identity.Features.v1.Groups.CreateGroup;
using Identity.Tests.Support;
using Shouldly;
using Xunit;

namespace Identity.Tests.Validators;

public sealed class CreateGroupCommandValidatorTests
{
    private readonly CreateGroupCommandValidator _validator = new(SharedResourcesLocalizerFactory.Create());

    private static CreateGroupCommand Group(string name = "Developers", string? description = null) =>
        new(name, description, false, null);

    [Fact]
    public void Name_Should_Pass_When_Valid()
    {
        var result = _validator.Validate(Group());

        result.Errors.ShouldNotContain(error => error.PropertyName == "Name");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void Name_Should_Fail_When_Empty(string? name)
    {
        var result = _validator.Validate(Group(name: name!));

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(error => error.PropertyName == "Name");
    }

    [Fact]
    public void Name_Should_Fail_When_ExceedsMaxLength()
    {
        var result = _validator.Validate(Group(name: new string('a', 257)));

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(error => error.PropertyName == "Name");
    }

    [Fact]
    public void Name_Should_Pass_When_ExactlyMaxLength()
    {
        var result = _validator.Validate(Group(name: new string('a', 256)));

        result.Errors.ShouldNotContain(error => error.PropertyName == "Name");
    }

    [Fact]
    public void Name_Should_Have_CorrectErrorMessage_When_Empty()
    {
        var result = _validator.Validate(Group(name: ""));

        result.Errors.ShouldContain(error =>
            error.PropertyName == "Name" && error.ErrorMessage == "Group name is required.");
    }

    [Fact]
    public void Name_Should_Have_CorrectErrorMessage_When_TooLong()
    {
        var result = _validator.Validate(Group(name: new string('a', 257)));

        result.Errors.ShouldContain(error =>
            error.PropertyName == "Name" && error.ErrorMessage == "Group name must not exceed 256 characters.");
    }

    [Fact]
    public void Description_Should_Pass_When_Null()
    {
        var result = _validator.Validate(Group());

        result.Errors.ShouldNotContain(error => error.PropertyName == "Description");
    }

    [Fact]
    public void Description_Should_Pass_When_Empty()
    {
        var result = _validator.Validate(Group(description: ""));

        result.Errors.ShouldNotContain(error => error.PropertyName == "Description");
    }

    [Fact]
    public void Description_Should_Pass_When_Valid()
    {
        var result = _validator.Validate(Group(description: "Software development team"));

        result.Errors.ShouldNotContain(error => error.PropertyName == "Description");
    }

    [Fact]
    public void Description_Should_Fail_When_ExceedsMaxLength()
    {
        var result = _validator.Validate(Group(description: new string('a', 1025)));

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(error => error.PropertyName == "Description");
    }

    [Fact]
    public void Description_Should_Pass_When_ExactlyMaxLength()
    {
        var result = _validator.Validate(Group(description: new string('a', 1024)));

        result.Errors.ShouldNotContain(error => error.PropertyName == "Description");
    }

    [Fact]
    public void Description_Should_Have_CorrectErrorMessage_When_TooLong()
    {
        var result = _validator.Validate(Group(description: new string('a', 1025)));

        result.Errors.ShouldContain(error =>
            error.PropertyName == "Description" && error.ErrorMessage == "Description must not exceed 1024 characters.");
    }

    [Fact]
    public void Validate_Should_Pass_When_AllFieldsValid()
    {
        var group = new CreateGroupCommand(
            "Engineering Team",
            "All software engineers",
            true,
            ["role-1", "role-2"]);

        var result = _validator.Validate(group);

        result.IsValid.ShouldBeTrue();
        result.Errors.ShouldBeEmpty();
    }

    [Fact]
    public void Validate_Should_Pass_When_OptionalFieldsAreNull()
    {
        var result = _validator.Validate(Group(name: "Basic Group"));

        result.IsValid.ShouldBeTrue();
    }

    [Fact]
    public void Validate_Should_Fail_When_BothNameAndDescriptionInvalid()
    {
        var result = _validator.Validate(Group(name: "", description: new string('a', 1025)));

        result.IsValid.ShouldBeFalse();
        result.Errors.Count.ShouldBe(2);
    }
}
