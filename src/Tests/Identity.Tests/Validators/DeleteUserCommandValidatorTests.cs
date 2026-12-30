using GhaylStack.Modules.Identity.Contracts.v1.Users.DeleteUser;
using GhaylStack.Modules.Identity.Features.v1.Users.DeleteUser;
using Identity.Tests.Support;
using Shouldly;
using Xunit;

namespace Identity.Tests.Validators;

public sealed class DeleteUserCommandValidatorTests
{
    private readonly DeleteUserCommandValidator _validator = new(SharedResourcesLocalizerFactory.Create());

    [Fact]
    public void Validate_Should_Pass_When_IdIsProvided()
    {
        var deletion = new DeleteUserCommand("user-123");

        _validator.Validate(deletion).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void Validate_Should_Fail_When_IdIsEmpty(string? id)
    {
        var deletion = new DeleteUserCommand(id!);
        var outcome = _validator.Validate(deletion);

        outcome.IsValid.ShouldBeFalse();
        outcome.Errors.ShouldContain(error =>
            error.PropertyName == "Id" && error.ErrorMessage == "User ID is required.");
    }
}
