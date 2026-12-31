using System.Globalization;
using FluentValidation;
using FluentValidation.Results;
using Xunit;

namespace Architecture.Tests;

public sealed partial class CommandValidationTests
{
    private const string MixedWhitespace = "\t\u00A0\u2003\u3000\r\n";

    private static async Task CheckText<T>(AbstractValidator<T> validator, Func<string, T> create, Field field)
        where T : class
    {
        foreach (string blank in new[] { null!, string.Empty, MixedWhitespace })
        {
            await Check(validator, create(blank), field.Missing).ConfigureAwait(true);
        }
        await Check(validator, create(" PaDdEd ")).ConfigureAwait(true);
        await Check(validator, create("\u200D")).ConfigureAwait(true);
        if (field.Limit == 0)
        {
            await Check(validator, create(new string('z', 32_769))).ConfigureAwait(true);
            return;
        }

        // At the upper endpoint these inputs occupy exactly Limit UTF-16 code units.
        foreach (int size in new[] { field.Limit - 1, field.Limit, field.Limit + 1 })
        {
            Failure[] nonblank = size > field.Limit ? [field.Invalid] : [];
            foreach (string suffix in new[] { "x ", "\U0001F331", "e\u0301", "\uD800", "\uDC00" })
            {
                string text = " " + new string('x', size - suffix.Length - 1) + suffix;
                await Check(validator, create(text), nonblank).ConfigureAwait(true);
            }
            Failure[] blank = size > field.Limit ? [field.Missing, field.Invalid] : [field.Missing];
            await Check(validator, create(new string(' ', size)), blank).ConfigureAwait(true);
        }

        validator.ClassLevelCascadeMode = CascadeMode.Stop;
        await Check(validator, create(new string(' ', field.Limit + 1)), field.Missing, field.Invalid)
            .ConfigureAwait(true);
        validator.ClassLevelCascadeMode = CascadeMode.Continue;
    }

    private static async Task CheckCultures<T>(AbstractValidator<T> validator, T invalid, Failure[] expected)
        where T : class
    {
        var previousUi = CultureInfo.CurrentUICulture;
        var previousFormat = CultureInfo.CurrentCulture;
        try
        {
            foreach (var (ui, format) in new[] { ("en-US", "en-US"), ("ar-OM", ""), ("pt-BR", "ar-OM"), ("en-US", "pt-BR") })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(ui);
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(format);
                await Check(validator, invalid, expected).ConfigureAwait(true);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUi;
            CultureInfo.CurrentCulture = previousFormat;
        }
    }

    // Synchronous callers and the asynchronous pipeline must observe the same ordered failures.
    private static ValidationResult ValidateSynchronously<T>(IValidator<T> validator, T command)
        where T : class => validator.Validate(command);

    private static async Task Check<T>(IValidator<T> validator, T command, params Failure[] expected)
        where T : class
    {
        var properties = typeof(T).GetProperties();
        var before = properties.Select(p => p.GetValue(command)).ToArray();
        CheckResult(ValidateSynchronously(validator, command), command, expected);
        Assert.Equal(before, properties.Select(p => p.GetValue(command)));
        var result = await validator.ValidateAsync(command, TestContext.Current.CancellationToken).ConfigureAwait(true);
        CheckResult(result, command, expected);
        Assert.Equal(before, properties.Select(p => p.GetValue(command)));
    }

    private static void CheckResult<T>(ValidationResult result, T command, Failure[] expected)
        where T : class
    {
        Assert.Equal(expected.Length == 0, result.IsValid);
        Assert.Equal(expected.Select(f => (f.Field.Name, f.Code)),
            result.Errors.Select(e => (e.PropertyName, e.ErrorCode)));
        foreach (var (failure, error) in expected.Zip(result.Errors))
        {
            object? value = typeof(T).GetProperty(failure.Field.Name)!.GetValue(command);
            Assert.Equal(value, error.AttemptedValue);
            Assert.Equal(Severity.Error, error.Severity);
            Assert.Null(error.CustomState);
            CheckMessage(failure, value, error);
        }
    }

    private static void CheckMessage(Failure expected, object? value, ValidationFailure actual)
    {
        var field = expected.Field;
        var formatter = ValidatorOptions.Global.MessageFormatterFactory()
            .AppendPropertyName(field.Label)
            .AppendPropertyValue(value!)
            .AppendArgument("PropertyPath", field.Name);
        if (expected.Code == Maximum)
        {
            formatter.AppendArgument("MinLength", 0)
                .AppendArgument("MaxLength", field.Limit)
                .AppendArgument("TotalLength", Assert.IsType<string>(value).Length);
        }

        var placeholders = actual.FormattedMessagePlaceholderValues;
        Assert.Equal(formatter.PlaceholderValues.Keys.Order(StringComparer.Ordinal),
            placeholders.Keys.Order(StringComparer.Ordinal));
        foreach (var (name, argument) in formatter.PlaceholderValues)
        {
            Assert.Equal(argument, placeholders[name]);
        }
        var template = ValidatorOptions.Global.LanguageManager.GetString(expected.Code, CultureInfo.CurrentUICulture);
        Assert.Equal(formatter.BuildMessage(template), actual.ErrorMessage);
    }
}
