using GhaylStack.Modules.Identity.Contracts.v1.Tokens.TokenGeneration;
using GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;
using Shouldly;
using Xunit;

namespace Identity.Tests.Validators;

public sealed class GenerateTokenCommandValidatorTests
{
    private const string ExampleEmail = "user@example.com";
    private const string ExamplePassword = "password123";
    private readonly GenerateTokenCommandValidator _validator = new();

    [Fact]
    public void Email_Should_Pass_When_Valid()
    {
        var signIn = new GenerateTokenCommand(ExampleEmail, ExamplePassword);

        _validator.Validate(signIn).Errors.ShouldNotContain(error => error.PropertyName == "Email");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void Email_Should_Fail_When_Empty(string? email)
    {
        var outcome = _validator.Validate(new GenerateTokenCommand(email!, ExamplePassword));

        outcome.IsValid.ShouldBeFalse();
        outcome.Errors.ShouldContain(error => error.PropertyName == "Email");
    }

    [Theory]
    [InlineData("invalid")]
    [InlineData("invalid@")]
    [InlineData("@example.com")]
    [InlineData("user@")]
    [InlineData("user.example.com")]
    public void Email_Should_Fail_When_InvalidFormat(string email)
    {
        var outcome = _validator.Validate(new GenerateTokenCommand(email, ExamplePassword));

        outcome.IsValid.ShouldBeFalse();
        outcome.Errors.ShouldContain(error => error.PropertyName == "Email");
    }

    [Theory]
    [InlineData("user@example.com")]
    [InlineData("user.name@example.com")]
    [InlineData("user+tag@example.com")]
    [InlineData("user@subdomain.example.com")]
    public void Email_Should_Pass_When_ValidFormat(string email)
    {
        var signIn = new GenerateTokenCommand(email, ExamplePassword);

        _validator.Validate(signIn).Errors.ShouldNotContain(error => error.PropertyName == "Email");
    }

    [Fact]
    public void Password_Should_Pass_When_Valid()
    {
        var signIn = new GenerateTokenCommand(ExampleEmail, ExamplePassword);

        _validator.Validate(signIn).Errors.ShouldNotContain(error => error.PropertyName == "Password");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(null)]
    public void Password_Should_Fail_When_Empty(string? password)
    {
        var outcome = _validator.Validate(new GenerateTokenCommand(ExampleEmail, password!));

        outcome.IsValid.ShouldBeFalse();
        outcome.Errors.ShouldContain(error => error.PropertyName == "Password");
    }

    [Fact]
    public void Validate_Should_Pass_When_AllFieldsValid()
    {
        var outcome = _validator.Validate(new GenerateTokenCommand(ExampleEmail, "SecureP@ssw0rd!"));

        outcome.IsValid.ShouldBeTrue();
        outcome.Errors.ShouldBeEmpty();
    }

    [Fact]
    public void Validate_Should_Fail_When_AllFieldsInvalid()
    {
        var outcome = _validator.Validate(new GenerateTokenCommand("", ""));

        outcome.IsValid.ShouldBeFalse();
        outcome.Errors.Count.ShouldBeGreaterThanOrEqualTo(2);
    }
}
