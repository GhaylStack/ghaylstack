using GhaylStack.Modules.Identity.Contracts.v1.Users.ResetPassword;
using GhaylStack.Modules.Identity.Features.v1.Users.ResetPassword;
using Shouldly;
using Xunit;

namespace Identity.Tests.Validators;

public sealed class ResetPasswordCommandValidatorTests
{
    private readonly ResetPasswordCommandValidator _validator = new();

    private static ResetPasswordCommand Reset(
        string email = "test@example.com",
        string password = "Password123!",
        string token = "token") =>
        new() { Email = email, Password = password, Token = token };

    [Fact]
    public void Validate_Should_Pass_When_AllFieldsValid()
    {
        _validator.Validate(Reset(token: "valid-token")).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("12345")]
    public void Validate_Should_Fail_When_PasswordIsTooShort(string password)
    {
        var outcome = _validator.Validate(Reset(password: password));

        outcome.IsValid.ShouldBeFalse();
        outcome.Errors.ShouldContain(error => error.PropertyName == "Password");
    }

    [Fact]
    public void Validate_Should_Fail_When_EmailIsInvalid()
    {
        var outcome = _validator.Validate(Reset(email: "not-an-email"));

        outcome.IsValid.ShouldBeFalse();
        outcome.Errors.ShouldContain(error => error.PropertyName == "Email");
    }

    [Fact]
    public void Validate_Should_Fail_When_TokenIsEmpty()
    {
        var outcome = _validator.Validate(Reset(token: ""));

        outcome.IsValid.ShouldBeFalse();
        outcome.Errors.ShouldContain(error => error.PropertyName == "Token");
    }
}
