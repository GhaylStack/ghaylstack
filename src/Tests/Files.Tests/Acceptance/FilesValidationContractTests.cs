using System.Globalization;
using FluentValidation;
using FluentValidation.Internal;
using FluentValidation.Results;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Contracts.v1.Queries;
using GhaylStack.Modules.Files.Features.v1.ChangeVisibility;
using GhaylStack.Modules.Files.Features.v1.ListMyFiles;
using GhaylStack.Modules.Files.Features.v1.ListSharedFiles;
using GhaylStack.Modules.Files.Features.v1.ListTrashedFiles;
using GhaylStack.Modules.Files.Localization;
using Microsoft.Extensions.Localization;

namespace Files.Tests.Acceptance;

public sealed class FilesValidationContractTests
{
    private static readonly Guid Asset = new("00000000-0000-0000-0000-000000000001");
    private const string MessageKey = "Files.VisibilityInvalid";

    [Fact]
    public async Task Personal_page_has_a_hundred_item_cap()
    {
        Assert.Equal(new ListMyFilesQuery(1, 20), new ListMyFilesQuery());
        await CheckPaging(new ListMyFilesQueryValidator(), (page, size) => new ListMyFilesQuery(page, size),
            "Page", "Page", 100);
    }

    [Fact]
    public async Task Shared_page_has_a_hundred_item_cap()
    {
        Assert.Equal(new ListSharedFilesQuery(1, 20), new ListSharedFilesQuery());
        await CheckPaging(new ListSharedFilesQueryValidator(), (page, size) => new ListSharedFilesQuery(page, size),
            "Page", "Page", 100);
    }

    [Fact]
    public async Task Trash_uses_page_number_and_a_two_hundred_item_cap()
    {
        Assert.Equal(new ListTrashedFilesQuery(1, 20), new ListTrashedFilesQuery());
        await CheckPaging(new ListTrashedFilesQueryValidator(), (page, size) => new ListTrashedFilesQuery(page, size),
            "PageNumber", "Page Number", 200);
    }

    [Fact]
    public void Visibility_requires_a_localizer_but_defers_reading_it()
    {
        Assert.Throws<ArgumentNullException>("localizer", () => new ChangeFileVisibilityCommandValidator(null!));
        var spy = new RecordingLocalizer();
        var validator = new ChangeFileVisibilityCommandValidator(spy);
        var parameter = Assert.Single(VerifySurface(validator, "FileAssetId", "Visibility").GetParameters());
        Assert.Equal("localizer", parameter.Name);
        Assert.Equal(typeof(IStringLocalizer<FilesResources>), parameter.ParameterType);
        Assert.Empty(spy.Reads);
        Assert.Equal(0, (int)Visibility.Public);
        Assert.Equal(1, (int)Visibility.Private);
    }

    [Fact]
    public async Task Defined_and_undefined_visibility_are_evaluated_with_the_current_ui_culture()
    {
        var spy = new RecordingLocalizer();
        var validator = new ChangeFileVisibilityCommandValidator(spy);
        var original = CultureInfo.CurrentCulture;
        var originalUi = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var locale in new[] { "en-US", "ar-OM" })
            {
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                foreach (var id in new[] { Guid.Empty, Asset })
                {
                    foreach (int number in new[] { int.MinValue, -1, 0, 1, 2, int.MaxValue })
                    {
                        var request = new ChangeFileVisibilityCommand(id, (Visibility)number);
                        CheckVisibility(Synchronous(validator, request), spy, id, (Visibility)number);
                        CheckVisibility(await validator.ValidateAsync(request, TestContext.Current.CancellationToken),
                            spy, id, (Visibility)number);
                        Assert.Equal(new ChangeFileVisibilityCommand(id, (Visibility)number), request);
                    }
                }
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
            CultureInfo.CurrentUICulture = originalUi;
        }
    }

    [Fact]
    public void Excluded_and_skipped_fields_do_not_consult_the_localizer()
    {
        var spy = new RecordingLocalizer();
        var validator = new ChangeFileVisibilityCommandValidator(spy);
        var invalid = new ChangeFileVisibilityCommand(Guid.Empty, (Visibility)2);
        var idOnly = validator.Validate(invalid, options => options.IncludeProperties(x => x.FileAssetId));
        CheckVisibility(idOnly, spy, Guid.Empty, Visibility.Private);
        var visibilityOnly = validator.Validate(invalid, options => options.IncludeProperties(x => x.Visibility));
        CheckVisibility(visibilityOnly, spy, Asset, (Visibility)2);
        var validId = validator.Validate(invalid with { FileAssetId = Asset },
            options => options.IncludeProperties(x => x.FileAssetId));
        CheckVisibility(validId, spy, Asset, Visibility.Public);
        validator.RuleLevelCascadeMode = CascadeMode.Stop;
        CheckVisibility(validator.Validate(invalid), spy, Guid.Empty, (Visibility)2);
        validator.ClassLevelCascadeMode = CascadeMode.Stop;
        CheckVisibility(validator.Validate(invalid), spy, Guid.Empty, Visibility.Public);
        validator.RuleLevelCascadeMode = CascadeMode.Continue;
        CheckVisibility(validator.Validate(invalid), spy, Guid.Empty, Visibility.Public);
        validator.ClassLevelCascadeMode = CascadeMode.Continue;
        CheckVisibility(validator.Validate(invalid), spy, Guid.Empty, (Visibility)2);
    }

    [Fact]
    public async Task Cancellation_precedes_localization_and_does_not_affect_reuse()
    {
        var spy = new RecordingLocalizer();
        var validator = new ChangeFileVisibilityCommandValidator(spy);
        var invalid = new ChangeFileVisibilityCommand(Asset, (Visibility)(-1));
        var cancelled = new CancellationToken(canceled: true);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync(invalid, cancelled));
        Assert.Equal(cancelled, error.CancellationToken);
        Assert.Empty(spy.Reads);
        var token = TestContext.Current.CancellationToken;
        CheckVisibility(await validator.ValidateAsync(invalid, token), spy, Asset, (Visibility)(-1));
        var valid = new ChangeFileVisibilityCommand(Asset, Visibility.Public);
        CheckVisibility(await validator.ValidateAsync(valid, token), spy, Asset, Visibility.Public);
    }

    [Fact]
    public void A_missing_resource_is_passed_through_and_a_localizer_error_escapes_unchanged()
    {
        var spy = new RecordingLocalizer { Missing = true };
        var validator = new ChangeFileVisibilityCommandValidator(spy);
        var invalid = new ChangeFileVisibilityCommand(Asset, (Visibility)2);
        CheckVisibility(validator.Validate(invalid), spy, Asset, (Visibility)2);
        spy.Missing = false;
        spy.Error = new InvalidOperationException("Synthetic resource failure");
        var thrown = Assert.Throws<InvalidOperationException>(() => validator.Validate(invalid));
        Assert.Same(spy.Error, thrown);
        Assert.Equal((MessageKey, CultureInfo.CurrentUICulture.Name), Assert.Single(spy.Reads));
        spy.Reads.Clear();
        spy.Error = null;
        CheckVisibility(validator.Validate(invalid), spy, Asset, (Visibility)2);
    }

    private static System.Reflection.ConstructorInfo VerifySurface<T>(AbstractValidator<T> validator,
        string first, string second) where T : class
    {
        var type = validator.GetType();
        Assert.True(type.IsPublic && type.IsSealed);
        Assert.Equal(typeof(AbstractValidator<T>), type.BaseType);
        Assert.Contains(AssemblyScanner.FindValidatorsInAssembly(type.Assembly),
            entry => entry.ValidatorType == type && entry.InterfaceType == typeof(IValidator<T>));
        Assert.Equal(new[] { first, second },
            validator.CreateDescriptor().GetMembersWithValidators().Select(group => group.Key));
        Assert.Throws<InvalidOperationException>(() => validator.Validate((T)null!));
        return Assert.Single(type.GetConstructors());
    }

    private static async Task CheckPaging<T>(AbstractValidator<T> validator, Func<int, int, T> create,
        string pageName, string pageLabel, int cap) where T : class
    {
        Assert.Empty(VerifySurface(validator, pageName, "PageSize").GetParameters());
        var invalid = create(0, 201);
        var token = TestContext.Current.CancellationToken;
        var cancelled = new CancellationToken(canceled: true);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync(invalid, cancelled)).ConfigureAwait(true);
        Assert.Equal(cancelled, error.CancellationToken);
        CheckSelection(validator, invalid, pageName, pageLabel, cap);

        var original = CultureInfo.CurrentCulture;
        var originalUi = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var locale in new[] { "en-US", "ar-OM" })
            {
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                foreach (int page in new[] { int.MinValue, -1, 0, 1, int.MaxValue })
                {
                    foreach (int size in new[] { int.MinValue, -1, 0, 1, 20, 100, 101, 200, 201, int.MaxValue })
                    {
                        var request = create(page, size);
                        CheckPage(Synchronous(validator, request), page, size, pageName, pageLabel, cap);
                        CheckPage(await validator.ValidateAsync(request, token).ConfigureAwait(true),
                            page, size, pageName, pageLabel, cap);
                        Assert.Equal(create(page, size), request);
                    }
                }
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
            CultureInfo.CurrentUICulture = originalUi;
        }
    }

    private static void CheckSelection<T>(AbstractValidator<T> validator, T request,
        string pageName, string pageLabel, int cap) where T : class
    {
        var pageOnly = validator.Validate(request, options => options.IncludeProperties(pageName));
        CheckPage(pageOnly, 0, 20, pageName, pageLabel, cap);
        var sizeOnly = validator.Validate(request, options => options.IncludeProperties("PageSize"));
        CheckPage(sizeOnly, 1, 201, pageName, pageLabel, cap);
        var reversed = validator.Validate(request, options => options.IncludeProperties("PageSize", pageName));
        CheckPage(reversed, 0, 201, pageName, pageLabel, cap);
        validator.RuleLevelCascadeMode = CascadeMode.Stop;
        CheckPage(validator.Validate(request), 0, 201, pageName, pageLabel, cap);
        validator.ClassLevelCascadeMode = CascadeMode.Stop;
        CheckPage(validator.Validate(request), 0, 20, pageName, pageLabel, cap);
        validator.RuleLevelCascadeMode = CascadeMode.Continue;
        CheckPage(validator.Validate(request), 0, 20, pageName, pageLabel, cap);
        validator.ClassLevelCascadeMode = CascadeMode.Continue;
        CheckPage(validator.Validate(request), 0, 201, pageName, pageLabel, cap);
    }

    private static ValidationResult Synchronous<T>(AbstractValidator<T> validator, T request) =>
        validator.Validate(request);

    private static void CheckPage(ValidationResult result, int page, int size,
        string pageName, string pageLabel, int cap)
    {
        int index = 0;
        if (page < 1)
        {
            CheckFailure(result.Errors[index++], pageName, pageLabel, page, "GreaterThanOrEqualValidator",
                null, ("ComparisonValue", 1));
        }
        if (size < 1 || size > cap)
        {
            CheckFailure(result.Errors[index++], "PageSize", "Page Size", size, "InclusiveBetweenValidator",
                null, ("From", 1), ("To", cap));
        }
        Assert.Equal(index, result.Errors.Count);
        Assert.Equal(index == 0, result.IsValid);
    }

    private static void CheckVisibility(ValidationResult result, RecordingLocalizer spy, Guid id, Visibility value)
    {
        int index = 0;
        if (id == Guid.Empty)
        {
            CheckFailure(result.Errors[index++], "FileAssetId", "File Asset Id", id, "NotEmptyValidator", null);
        }
        if (value is not (Visibility.Public or Visibility.Private))
        {
            var locale = CultureInfo.CurrentUICulture.Name;
            Assert.Equal((MessageKey, locale), Assert.Single(spy.Reads));
            var expected = spy.Missing ? MessageKey : $"{locale} Visibility {value} Visibility";
            CheckFailure(result.Errors[index++], "Visibility", "Visibility", value, "EnumValidator", expected);
            spy.Reads.Clear();
        }
        Assert.Empty(spy.Reads);
        Assert.Equal(index, result.Errors.Count);
        Assert.Equal(index == 0, result.IsValid);
    }

    private static void CheckFailure(ValidationFailure failure, string path, string display, object attempted,
        string code, string? message, params (string Name, int Value)[] boundaries)
    {
        Assert.Equal(path, failure.PropertyName);
        Assert.Equal(code, failure.ErrorCode);
        Assert.Equal(attempted, failure.AttemptedValue);
        Assert.Equal(Severity.Error, failure.Severity);
        Assert.Null(failure.CustomState);
        var args = failure.FormattedMessagePlaceholderValues;
        Assert.Equal(path, args["PropertyPath"]);
        Assert.Equal(display, args["PropertyName"]);
        Assert.Equal(attempted, args["PropertyValue"]);
        var formatter = new MessageFormatter().AppendPropertyName(display).AppendPropertyValue(attempted);
        foreach (var (name, value) in boundaries)
        {
            Assert.Equal(value, args[name]);
            formatter.AppendArgument(name, value);
        }
        var template = ValidatorOptions.Global.LanguageManager.GetString(code, CultureInfo.CurrentUICulture);
        Assert.Equal(message ?? formatter.BuildMessage(template), failure.ErrorMessage);
    }

    private sealed class RecordingLocalizer : IStringLocalizer<FilesResources>
    {
        public List<(string Key, string Locale)> Reads { get; } = [];
        public bool Missing { get; set; }
        public InvalidOperationException? Error { get; set; }

        public LocalizedString this[string name]
        {
            get
            {
                var locale = CultureInfo.CurrentUICulture.Name;
                Reads.Add((name, locale));
                if (Error is not null)
                {
                    throw Error;
                }
                var template = Missing ? name : locale + " {PropertyName} {PropertyValue} {PropertyPath}";
                return new LocalizedString(name, template, resourceNotFound: Missing);
            }
        }

        public LocalizedString this[string name, params object[] arguments] =>
            throw new InvalidOperationException("Unexpected formatting lookup");

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) =>
            throw new InvalidOperationException("Unexpected resource enumeration");
    }
}
