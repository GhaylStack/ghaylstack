using System.Globalization;
using FluentValidation;
using FluentValidation.Internal;
using FluentValidation.Results;
using GhaylStack.Modules.Notifications.Contracts.v1.Queries;
using GhaylStack.Modules.Notifications.Features.v1.ListNotifications;

namespace Notifications.Tests.Acceptance;

public sealed class NotificationsValidationContractTests
{
    [Fact]
    public void Inbox_validator_is_discoverable_and_omission_uses_the_contract_defaults()
    {
        var type = typeof(ListNotificationsQueryValidator);
        Assert.True(type.IsPublic && type.IsSealed);
        Assert.Equal(typeof(AbstractValidator<ListNotificationsQuery>), type.BaseType);
        Assert.Empty(Assert.Single(type.GetConstructors()).GetParameters());
        Assert.Contains(AssemblyScanner.FindValidatorsInAssembly(type.Assembly),
            entry => entry.ValidatorType == type && entry.InterfaceType == typeof(IValidator<ListNotificationsQuery>));

        var validator = new ListNotificationsQueryValidator();
        var defaults = new ListNotificationsQuery();
        Assert.Equal(new ListNotificationsQuery(false, 1, 50), defaults);
        Assert.True(validator.Validate(defaults).IsValid);
        Assert.Equal(new[] { "Page", "PageSize" },
            validator.CreateDescriptor().GetMembersWithValidators().Select(group => group.Key));
        Assert.Throws<InvalidOperationException>(() => validator.Validate((ListNotificationsQuery)null!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Each_filter_preserves_raw_page_and_size_across_the_full_range(bool unreadOnly)
    {
        var validator = new ListNotificationsQueryValidator();
        var token = TestContext.Current.CancellationToken;
        var original = CultureInfo.CurrentCulture;
        var originalUi = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var locale in new[] { "en-US", "ar-OM" })
            {
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                foreach (int page in new[] { int.MinValue, -1, 0, 1, int.MaxValue })
                {
                    foreach (int size in new[] { int.MinValue, -1, 0, 1, 50, 100, 101, 200, 201, int.MaxValue })
                    {
                        var request = new ListNotificationsQuery(unreadOnly, page, size);
                        CheckSynchronous(validator, request, page, size);
                        Check(await validator.ValidateAsync(request, token), page, size);
                        Assert.Equal(new ListNotificationsQuery(unreadOnly, page, size), request);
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

    private static void CheckSynchronous(ListNotificationsQueryValidator validator, ListNotificationsQuery request,
        int page, int size) => Check(validator.Validate(request), page, size);

    [Fact]
    public void Selection_and_cascade_respect_rule_order()
    {
        var validator = new ListNotificationsQueryValidator();
        var invalid = new ListNotificationsQuery(true, 0, 201);
        Check(validator.Validate(invalid, options => options.IncludeProperties(x => x.Page)), 0, 50);
        Check(validator.Validate(invalid, options => options.IncludeProperties(x => x.PageSize)), 1, 201);
        Check(validator.Validate(invalid, options => options.IncludeProperties("PageSize", "Page")), 0, 201);
        Assert.True(validator.Validate(invalid, options => options.IncludeProperties(x => x.UnreadOnly)).IsValid);
        validator.RuleLevelCascadeMode = CascadeMode.Stop;
        Check(validator.Validate(invalid), 0, 201);
        validator.ClassLevelCascadeMode = CascadeMode.Stop;
        Check(validator.Validate(invalid), 0, 50);
        validator.RuleLevelCascadeMode = CascadeMode.Continue;
        Check(validator.Validate(invalid), 0, 50);
        validator.ClassLevelCascadeMode = CascadeMode.Continue;

        Check(validator.Validate(invalid), 0, 201);
    }

    [Fact]
    public async Task Pre_cancellation_preserves_the_token_and_allows_reuse()
    {
        var validator = new ListNotificationsQueryValidator();
        var invalid = new ListNotificationsQuery(true, 0, 201);
        var cancelled = new CancellationToken(canceled: true);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync(invalid, cancelled));
        Assert.Equal(cancelled, error.CancellationToken);
        Check(await validator.ValidateAsync(invalid, TestContext.Current.CancellationToken), 0, 201);
        Check(await validator.ValidateAsync(new ListNotificationsQuery(), TestContext.Current.CancellationToken), 1, 50);
    }

    private static void Check(ValidationResult result, int page, int size)
    {
        int index = 0;
        if (page < 1)
        {
            CheckFailure(result.Errors[index++], "Page", "Page", page, "GreaterThanOrEqualValidator",
                ("ComparisonValue", 1));
        }
        if (size is < 1 or > 200)
        {
            CheckFailure(result.Errors[index++], "PageSize", "Page Size", size, "InclusiveBetweenValidator",
                ("From", 1), ("To", 200));
        }
        Assert.Equal(index, result.Errors.Count);
        Assert.Equal(index == 0, result.IsValid);
    }

    private static void CheckFailure(ValidationFailure failure, string path, string display, int attempted,
        string code, params (string Name, int Value)[] boundaries)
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
        Assert.Equal(formatter.BuildMessage(template), failure.ErrorMessage);
    }
}
