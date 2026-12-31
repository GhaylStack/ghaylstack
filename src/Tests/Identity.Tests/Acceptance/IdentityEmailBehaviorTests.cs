using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using FluentValidation.Results;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.TokenGeneration;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ForgotPassword;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ResetPassword;
using GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;
using GhaylStack.Modules.Identity.Features.v1.Users.ForgotPassword;
using GhaylStack.Modules.Identity.Features.v1.Users.ResetPassword;
using Xunit;

namespace Identity.Tests.Validators;

public sealed class IdentityEmailBehaviorTests
{
    private static readonly (string, string) MissingEmail = ("Email", "NotEmptyValidator");
    private static readonly (string, string) BadFormat = ("Email", "EmailValidator");
    private static readonly (string, string) MissingPassword = ("Password", "NotEmptyValidator");
    private static readonly (string, string) ShortPassword = ("Password", "MinimumLengthValidator");
    private static readonly (string, string) MissingToken = ("Token", "NotEmptyValidator");

    [Theory]
    [InlineData("")]
    [InlineData("\u2003\u00A0\t")]
    public async Task Changing_rule_cascade_after_construction_preserves_error_order_by_operation(string blank)
    {
        var forgot = new ForgotPasswordCommandValidator();
        var login = new GenerateTokenCommandValidator();
        var reset = new ResetPasswordCommandValidator();
        var recovery = new ForgotPasswordCommand { Email = blank };
        var credentials = new GenerateTokenCommand(blank, blank);
        var replacement = new ResetPasswordCommand { Email = blank, Password = blank, Token = blank };

        await CheckBoth(login, credentials, MissingEmail, MissingPassword);
        await CheckBoth(reset, replacement, MissingEmail, BadFormat, MissingPassword, ShortPassword, MissingToken);

        forgot.RuleLevelCascadeMode = CascadeMode.Stop;
        login.RuleLevelCascadeMode = CascadeMode.Stop;
        reset.RuleLevelCascadeMode = CascadeMode.Stop;
        await CheckBoth(reset, replacement, MissingEmail, MissingPassword, MissingToken);

        forgot.RuleLevelCascadeMode = CascadeMode.Continue;
        login.RuleLevelCascadeMode = CascadeMode.Continue;
        reset.RuleLevelCascadeMode = CascadeMode.Continue;
        await CheckBoth(forgot, recovery, MissingEmail);
        await CheckBoth(login, credentials, MissingEmail, BadFormat, MissingPassword);
        await CheckBoth(reset, replacement, MissingEmail, BadFormat, MissingPassword, ShortPassword, MissingToken);

        login.ClassLevelCascadeMode = CascadeMode.Stop;
        reset.ClassLevelCascadeMode = CascadeMode.Stop;
        await CheckBoth(login, credentials, MissingEmail, BadFormat);
        await CheckBoth(reset, replacement, MissingEmail, BadFormat);
    }

    [Fact]
    public async Task Missing_values_do_not_accumulate_format_or_length_failures_under_continuation()
    {
        var login = new GenerateTokenCommandValidator { RuleLevelCascadeMode = CascadeMode.Continue };
        await CheckBoth(login, new GenerateTokenCommand(null!, null!), MissingEmail, MissingPassword);
        await CheckBoth(new ResetPasswordCommandValidator(), new ResetPasswordCommand(),
            MissingEmail, MissingPassword, MissingToken);
    }

    [Fact]
    public async Task Shared_email_acceptance_preserves_the_different_password_boundaries()
    {
        var forgot = new ForgotPasswordCommandValidator();
        var login = new GenerateTokenCommandValidator();
        var reset = new ResetPasswordCommandValidator();
        foreach (string email in new[] { "مستخدم@مثال", " \t@\u2003 ", new string('x', 320) + "@a" })
        {
            var recovery = new ForgotPasswordCommand { Email = email };
            var credentials = new GenerateTokenCommand(email, "x", "opaque");
            var replacement = new ResetPasswordCommand { Email = email, Password = "ab\U0001F331cd", Token = "t" };
            await CheckBoth(forgot, recovery);
            await CheckBoth(login, credentials);
            await CheckBoth(reset, replacement);
            replacement.Password = "ab\U0001F331c";
            await CheckBoth(reset, replacement, ShortPassword);
            Assert.Same(email, recovery.Email);
            Assert.Same(email, credentials.Email);
            Assert.Same(email, replacement.Email);
        }
    }

    [Fact]
    public async Task Selected_email_recovers_after_cancellation_and_uses_the_active_ui_language()
    {
        const string malformed = "  مستخدم＠نطاق  "; // Fullwidth sign, no ASCII delimiter.
        await CheckSelection(new ForgotPasswordCommandValidator(),
            new ForgotPasswordCommand { Email = "a@b" }, new ForgotPasswordCommand { Email = malformed }, malformed);
        await CheckSelection(new GenerateTokenCommandValidator(),
            new GenerateTokenCommand("a@b", ""), new GenerateTokenCommand(malformed, ""), malformed);
        await CheckSelection(new ResetPasswordCommandValidator(),
            new ResetPasswordCommand { Email = "a@b" }, new ResetPasswordCommand { Email = malformed }, malformed);
    }

    private static async Task CheckSelection<T>(IValidator<T> validator, T accepted, T rejected, string value)
        where T : class
    {
        var token = TestContext.Current.CancellationToken;
        using var source = CancellationTokenSource.CreateLinkedTokenSource(token);
        await source.CancelAsync();
        var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            validator.ValidateAsync(accepted, options => options.IncludeProperties("Email"), source.Token));
        Assert.Equal(source.Token, cancelled.CancellationToken);

        var selected = await validator.ValidateAsync(accepted, options => options.IncludeProperties("Email"), token);
        Assert.Empty(selected.Errors);
        var excluded = await validator.ValidateAsync(rejected,
            options => options.IncludeProperties(nameof(GenerateTokenCommand.TwoFactorCode)), token);
        Assert.Empty(excluded.Errors);

        var original = CultureInfo.CurrentUICulture;
        var format = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            foreach (string locale in new[] { "ar-OM", "en-US" })
            {
                var ui = CultureInfo.GetCultureInfo(locale);
                CultureInfo.CurrentUICulture = ui;
                var result = await validator.ValidateAsync(rejected, options => options.IncludeProperties("Email"), token);
                var error = Assert.Single(result.Errors);
                Assert.Equal(BadFormat, (error.PropertyName, error.ErrorCode));
                Assert.Equal(value, error.AttemptedValue);
                Assert.Equal("Email", error.FormattedMessagePlaceholderValues["PropertyPath"]);
                Assert.Equal("Email", error.FormattedMessagePlaceholderValues["PropertyName"]);
                Assert.Equal(value, error.FormattedMessagePlaceholderValues["PropertyValue"]);
                var message = ValidatorOptions.Global.LanguageManager.GetString("EmailValidator", ui);
                var formatter = ValidatorOptions.Global.MessageFormatterFactory()
                    .AppendPropertyName("Email").AppendPropertyValue(value).AppendArgument("PropertyPath", "Email");
                Assert.Equal(formatter.BuildMessage(message), error.ErrorMessage);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = original;
            CultureInfo.CurrentCulture = format;
        }
    }

    private static ValidationResult Synchronous<T>(IValidator<T> validator, T command)
        where T : class => validator.Validate(command);

    private static async Task CheckBoth<T>(IValidator<T> validator, T command, params (string, string)[] expected)
        where T : class
    {
        Check(Synchronous(validator, command));
        Check(await validator.ValidateAsync(command, TestContext.Current.CancellationToken));

        void Check(ValidationResult result)
        {
            Assert.Equal(expected.Length == 0, result.IsValid);
            Assert.Equal(expected, result.Errors.Select(error => (error.PropertyName, error.ErrorCode)));
        }
    }
}
