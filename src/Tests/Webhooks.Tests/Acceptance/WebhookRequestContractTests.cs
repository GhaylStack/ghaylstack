using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using FluentValidation.Results;
using GhaylStack.Modules.Webhooks.Contracts.v1.DeleteWebhookSubscription;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookDeliveries;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookSubscriptions;
using GhaylStack.Modules.Webhooks.Contracts.v1.TestWebhookSubscription;
using GhaylStack.Modules.Webhooks.Features.v1.DeleteWebhookSubscription;
using GhaylStack.Modules.Webhooks.Features.v1.GetWebhookDeliveries;
using GhaylStack.Modules.Webhooks.Features.v1.GetWebhookSubscriptions;
using GhaylStack.Modules.Webhooks.Features.v1.TestWebhookSubscription;
using Xunit;

namespace GhaylStack.Webhooks.Tests.Acceptance;

public sealed class WebhookRequestContractTests
{
    private static readonly Guid Scope = new("aaaaaaaa-1111-4333-8bbb-000000000001");
    private static readonly Expected MissingId = new("Id", "Id", "NotEmptyValidator", Guid.Empty);
    private static readonly Expected MissingScope = new("SubscriptionId", "Subscription Id", "NotEmptyValidator", Guid.Empty);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly DeleteWebhookSubscriptionCommandValidator _delete = new();
    private readonly TestWebhookSubscriptionCommandValidator _test = new();
    private readonly GetWebhookSubscriptionsQueryValidator _subscriptions = new();
    private readonly GetWebhookDeliveriesQueryValidator _deliveries = new();

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000", false)]
    [InlineData("00000000-0000-0000-0000-000000000001", true)]
    [InlineData("aaaaaaaa-1111-4333-8bbb-000000000001", true)]
    [InlineData("01900000-0000-7000-8000-000000000000", true)]
    [InlineData("ffffffff-ffff-ffff-ffff-ffffffffffff", true)]
    public async Task Commands_and_delivery_scope_require_only_a_nonempty_identifier(string value, bool valid)
    {
        var id = Guid.Parse(value);
        var delete = new DeleteWebhookSubscriptionCommand(id);
        var test = new TestWebhookSubscriptionCommand(id);
        var deliveries = new GetWebhookDeliveriesQuery(id);
        Expected[] errors = valid ? [] : [MissingId];
        await CheckBoth(_delete, delete, errors);
        await CheckBoth(_test, test, errors);
        await CheckBoth(_deliveries, deliveries, valid ? [] : [MissingScope]);
        Assert.Equal(id, delete.Id);
        Assert.Equal(id, test.Id);
        Assert.Equal(id, deliveries.SubscriptionId);
        Assert.Equal(1, deliveries.PageNumber);
        Assert.Equal(10, deliveries.PageSize);
    }

    [Fact]
    public async Task Omitted_subscription_paging_stays_on_the_first_ten_records()
    {
        var request = new GetWebhookSubscriptionsQuery();
        await CheckBoth(_subscriptions, request);
        Assert.Equal(1, request.PageNumber);
        Assert.Equal(10, request.PageSize);
    }

    [Theory]
    [InlineData(1, 1, false, false)]
    [InlineData(1, 100, false, false)]
    [InlineData(int.MaxValue, 10, false, false)]
    [InlineData(0, 10, true, false)]
    [InlineData(-1, 10, true, false)]
    [InlineData(1, 0, false, true)]
    [InlineData(1, 101, false, true)]
    [InlineData(0, 0, true, true)]
    [InlineData(-1, 101, true, true)]
    [InlineData(int.MinValue, int.MinValue, true, true)]
    [InlineData(1, int.MaxValue, false, true)]
    public async Task Paging_failures_keep_their_order_with_or_without_delivery_scope(
        int page, int size, bool invalidPage, bool invalidSize)
    {
        var errors = new List<Expected>();
        if (invalidPage) errors.Add(Number(page));
        if (invalidSize) errors.Add(Size(size));
        var subscriptions = new GetWebhookSubscriptionsQuery(page, size);
        var scoped = new GetWebhookDeliveriesQuery(Scope, page, size);
        var unscoped = new GetWebhookDeliveriesQuery(Guid.Empty, page, size);
        await CheckBoth(_subscriptions, subscriptions, [.. errors]);
        await CheckBoth(_deliveries, scoped, [.. errors]);
        await CheckBoth(_deliveries, unscoped, [MissingScope, .. errors]);
        Assert.Equal(new GetWebhookSubscriptionsQuery(page, size), subscriptions);
        Assert.Equal(new GetWebhookDeliveriesQuery(Scope, page, size), scoped);
        Assert.Equal(new GetWebhookDeliveriesQuery(Guid.Empty, page, size), unscoped);
    }

    [Fact]
    public async Task Built_in_text_tracks_the_language_of_each_request()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (string language in new[] { "en", "ar", "en" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
                await CheckBoth(_delete, new DeleteWebhookSubscriptionCommand(Guid.Empty), MissingId);
                await CheckBoth(_test, new TestWebhookSubscriptionCommand(Guid.Empty), MissingId);
                await CheckBoth(_subscriptions, new GetWebhookSubscriptionsQuery(-2, 0), Number(-2), Size(0));
                await CheckBoth(_deliveries, new GetWebhookDeliveriesQuery(Guid.Empty, -2, 101),
                    MissingScope, Number(-2), Size(101));
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task Property_selection_uses_the_exact_request_member()
    {
        await CheckSelection(_delete, new DeleteWebhookSubscriptionCommand(Guid.Empty), MissingId);
        await CheckSelection(_test, new TestWebhookSubscriptionCommand(Guid.Empty), MissingId);
        await CheckSelection(_subscriptions, new GetWebhookSubscriptionsQuery(-1, 0), Number(-1), Size(0));
        await CheckSelection(_deliveries, new GetWebhookDeliveriesQuery(Guid.Empty, 0, 101),
            MissingScope, Number(0), Size(101));
    }

    [Fact]
    public async Task Cancellation_and_null_inputs_preserve_native_exceptions()
    {
        await CheckInterruption(_delete, new DeleteWebhookSubscriptionCommand(Guid.Empty));
        await CheckInterruption(_test, new TestWebhookSubscriptionCommand(Guid.Empty));
        await CheckInterruption(_subscriptions, new GetWebhookSubscriptionsQuery(0, 0));
        await CheckInterruption(_deliveries, new GetWebhookDeliveriesQuery(Guid.Empty, 0, 0));
    }

    [Fact]
    public async Task Successful_requests_do_not_clear_an_earlier_callers_failures()
    {
        var delete = await _delete.ValidateAsync(new DeleteWebhookSubscriptionCommand(Guid.Empty), Token);
        var test = await _test.ValidateAsync(new TestWebhookSubscriptionCommand(Guid.Empty), Token);
        var subscriptions = await _subscriptions.ValidateAsync(new GetWebhookSubscriptionsQuery(0, 0), Token);
        var deliveries = await _deliveries.ValidateAsync(new GetWebhookDeliveriesQuery(Guid.Empty, -1, 101), Token);
        await CheckBoth(_delete, new DeleteWebhookSubscriptionCommand(Scope));
        await CheckBoth(_test, new TestWebhookSubscriptionCommand(Scope));
        await CheckBoth(_subscriptions, new GetWebhookSubscriptionsQuery());
        await CheckBoth(_deliveries, new GetWebhookDeliveriesQuery(Scope));
        Check(delete, [MissingId]);
        Check(test, [MissingId]);
        Check(subscriptions, [Number(0), Size(0)]);
        Check(deliveries, [MissingScope, Number(-1), Size(101)]);
    }

    [Fact]
    public async Task Concurrent_requests_share_validators_but_keep_their_own_results()
    {
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(1, 24).Select(async i =>
        {
            await start.Task.WaitAsync(Token).ConfigureAwait(true);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(i % 2 == 0 ? "ar" : "en");
            Guid id = i % 3 == 0 ? Guid.Empty : Scope;
            Expected[] commandErrors = id == Guid.Empty ? [MissingId] : [];
            await CheckBoth(_delete, new DeleteWebhookSubscriptionCommand(id), commandErrors).ConfigureAwait(true);
            await CheckBoth(_test, new TestWebhookSubscriptionCommand(id), commandErrors).ConfigureAwait(true);
            int size = i % 4 == 0 ? i : 100 + i;
            Expected[] paging = size == i ? [] : [Size(size)];
            await CheckBoth(_subscriptions, new GetWebhookSubscriptionsQuery(i, size), paging).ConfigureAwait(true);
            Expected[] errors = id == Guid.Empty ? [MissingScope, .. paging] : paging;
            await CheckBoth(_deliveries, new GetWebhookDeliveriesQuery(id, i, size), errors).ConfigureAwait(true);
        }).ToArray();
        start.SetResult();
        await Task.WhenAll(requests);
    }

    private static async Task CheckSelection<T>(IValidator<T> validator, T request, params Expected[] errors)
    {
        foreach (string field in errors.Select(error => error.Property).Append("Unrelated"))
        {
            var expected = errors.Where(error => error.Property == field).ToArray();
            Check(validator.Validate(request, options => options.IncludeProperties(field)), expected);
            var result = await validator.ValidateAsync(request, options => options.IncludeProperties(field), Token)
                .ConfigureAwait(true);
            Check(result, expected);
        }
    }

    private static async Task CheckInterruption<T>(IValidator<T> validator, T request) where T : class
    {
        var cancelled = new CancellationToken(canceled: true);
        var abort = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            validator.ValidateAsync(request, cancelled)).ConfigureAwait(true);
        Assert.Equal(cancelled, abort.CancellationToken);
        var native = new InlineValidator<T>();
        var expected = Record.Exception(() => native.Validate((T)null!));
        Assert.NotNull(expected);
        var actual = Assert.Throws(expected.GetType(), () => validator.Validate(null!));
        Assert.Equal(expected.Message, actual.Message);
        var asyncFailure = await Assert.ThrowsAsync(expected.GetType(), () =>
            validator.ValidateAsync(null!, Token)).ConfigureAwait(true);
        Assert.Equal(expected.Message, asyncFailure.Message);
    }

    private static void CheckSynchronous<T>(IValidator<T> validator, T request, Expected[] errors) =>
        Check(validator.Validate(request), errors);

    private static async Task CheckBoth<T>(IValidator<T> validator, T request, params Expected[] errors)
    {
        CheckSynchronous(validator, request, errors);
        Check(await validator.ValidateAsync(request, Token).ConfigureAwait(true), errors);
    }

    private static void Check(ValidationResult result, Expected[] errors)
    {
        Assert.Equal(errors.Length == 0, result.IsValid);
        Assert.Equal(errors.Select(e => e.Property), result.Errors.Select(f => f.PropertyName));
        foreach (var (expected, failure) in errors.Zip(result.Errors))
        {
            Assert.Equal(expected.Code, failure.ErrorCode);
            Assert.Equal(expected.Value, failure.AttemptedValue);
            Assert.Equal(Severity.Error, failure.Severity);
            Assert.Null(failure.CustomState);
            var args = failure.FormattedMessagePlaceholderValues;
            Assert.Equal(expected.Display, args["PropertyName"]);
            Assert.Equal(expected.Property, args["PropertyPath"]);
            Assert.Equal(expected.Value, args["PropertyValue"]);
            if (expected.Property == "PageNumber")
                Assert.Equal(0, args["ComparisonValue"]);
            if (expected.Property == "PageSize")
            {
                Assert.Equal(1, args["From"]);
                Assert.Equal(100, args["To"]);
            }
            Assert.Equal(NativeText(expected), failure.ErrorMessage);
        }
    }

    private static string NativeText(Expected error)
    {
        string template = ValidatorOptions.Global.LanguageManager.GetString(error.Code, CultureInfo.CurrentUICulture);
        Assert.False(string.IsNullOrWhiteSpace(template));
        return template
            .Replace("{PropertyName}", error.Display, StringComparison.Ordinal)
            .Replace("{PropertyValue}", Convert.ToString(error.Value, CultureInfo.CurrentCulture), StringComparison.Ordinal)
            .Replace("{ComparisonValue}", "0", StringComparison.Ordinal)
            .Replace("{From}", "1", StringComparison.Ordinal)
            .Replace("{To}", "100", StringComparison.Ordinal);
    }

    private static Expected Number(int value) => new("PageNumber", "Page Number", "GreaterThanValidator", value);
    private static Expected Size(int value) => new("PageSize", "Page Size", "InclusiveBetweenValidator", value);
    private sealed record Expected(string Property, string Display, string Code, object Value);
}
