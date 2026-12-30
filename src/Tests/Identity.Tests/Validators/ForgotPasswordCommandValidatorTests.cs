using GhaylStack.Modules.Identity.Contracts.v1.Users.ForgotPassword;
using GhaylStack.Modules.Identity.Features.v1.Users.ForgotPassword;
using Shouldly;
using Xunit;

namespace Identity.Tests.Validators;

public sealed class ForgotPasswordCommandValidatorTests
{
    private readonly ForgotPasswordCommandValidator _validator = new();

    [Fact]
    public void Validate_Should_Pass_When_EmailIsValid()
    {
        var request = new ForgotPasswordCommand { Email = "test@example.com" };

        _validator.Validate(request).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void Validate_Should_Fail_When_EmailIsEmpty(string? email)
    {
        var outcome = _validator.Validate(new ForgotPasswordCommand { Email = email! });

        outcome.IsValid.ShouldBeFalse();
        outcome.Errors.ShouldContain(error => error.PropertyName == "Email");
    }

    [Theory]
    [InlineData("invalid-email")]
    [InlineData("test@")]
    [InlineData("@example.com")]
    public void Validate_Should_Fail_When_EmailIsInvalid(string email)
    {
        var outcome = _validator.Validate(new ForgotPasswordCommand { Email = email });

        outcome.IsValid.ShouldBeFalse();
        outcome.Errors.ShouldContain(error => error.PropertyName == "Email");
    }
}
