using System.Globalization;
using System.Linq;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Modules.Identity.Contracts.v1.Users.UpdateUser;
using GhaylStack.Modules.Identity.Features.v1.Users.UpdateUser;
using Identity.Tests.Support;
using Shouldly;
using Xunit;

namespace Identity.Tests.Validators;

public sealed class UpdateUserCommandValidatorTests
{
    private const string UserId = "user-123";
    private readonly UpdateUserCommandValidator _validator = new(SharedResourcesLocalizerFactory.Create());

    [Fact]
    public void Validate_Should_Pass_When_ValidMinimalCommand()
    {
        var update = new UpdateUserCommand { Id = UserId };

        _validator.Validate(update).IsValid.ShouldBeTrue();
    }

    [Fact]
    public void Validate_Should_Fail_When_IdIsEmpty()
    {
        var update = new UpdateUserCommand { Id = "" };
        var result = _validator.Validate(update);

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(error => error.PropertyName == nameof(UpdateUserCommand.Id));
    }

    [Fact]
    public void Validate_Should_Fail_When_FirstNameExceedsMaxLength()
    {
        var update = new UpdateUserCommand { Id = UserId, FirstName = new string('a', 51) };
        var result = _validator.Validate(update);

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(error => error.PropertyName == nameof(UpdateUserCommand.FirstName));
    }

    [Fact]
    public void Validate_Should_Fail_When_DeleteImageAndUploadImage_Simultaneously()
    {
        var update = new UpdateUserCommand
        {
            Id = UserId,
            DeleteCurrentImage = true,
            Image = new FileUploadRequest { FileName = "test.png", Data = [0] }
        };
        var result = WithCulture("en-US", () => _validator.Validate(update));

        result.IsValid.ShouldBeFalse();
        result.Errors.ShouldContain(error => error.ErrorMessage ==
            "You cannot upload a new image and delete the current one simultaneously.");
    }

    [Theory]
    [InlineData("pt-BR", true)]
    [InlineData("en-US", true)]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("pt-br", false)]
    [InlineData("PT-BR", false)]
    [InlineData("xx-YY", false)]
    [InlineData("notaculture", false)]
    public void Locale_Must_Be_Supported_Or_Null(string? locale, bool expectedValid)
    {
        var update = new UpdateUserCommand { Id = UserId, Locale = locale };
        var errors = _validator.Validate(update).Errors;

        errors.Any(error => error.PropertyName == nameof(UpdateUserCommand.Locale)).ShouldBe(!expectedValid);
    }

    [Fact]
    public void UserId_required_message_is_localized_under_ptBR()
    {
        var update = new UpdateUserCommand { Id = "" };
        var result = WithCulture("pt-BR", () => _validator.Validate(update));
        var missingId = result.Errors.Single(error => error.PropertyName == nameof(UpdateUserCommand.Id));

        missingId.ErrorMessage.ShouldBe("O ID do usuário é obrigatório.");
    }

    [Fact]
    public void Builtin_validation_message_is_localized_under_ptBR()
    {
        var update = new UpdateUserCommand { Id = UserId, PhoneNumber = new string('1', 16) };
        var result = WithCulture("pt-BR", () => _validator.Validate(update));
        var lengthError = result.Errors.Single(error => error.PropertyName == nameof(UpdateUserCommand.PhoneNumber));

        lengthError.ErrorMessage.ShouldBe(
            "'Phone Number' deve ser menor ou igual a 15 caracteres. Você digitou 16 caracteres.");
    }

    private static TResult WithCulture<TResult>(string tag, Func<TResult> action)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(tag);
            return action();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
