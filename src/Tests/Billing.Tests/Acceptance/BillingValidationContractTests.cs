using System.Globalization;
using FluentValidation;
using FluentValidation.Results;
using GhaylStack.Framework.Web.Mediator.Behaviors;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Contracts.v1.Invoices;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;
using GhaylStack.Modules.Billing.Features.v1.Invoices.GenerateInvoices;
using GhaylStack.Modules.Billing.Features.v1.Wallets.GetMyTopupRequests;
using GhaylStack.Modules.Billing.Features.v1.Wallets.GetTopupRequests;
using GhaylStack.Modules.Billing.Features.v1.Wallets.RejectTopupRequest;
using Xunit;

namespace Billing.Tests.Acceptance;

public sealed class BillingValidationContractTests
{
    private static readonly Guid RequestId = new("00000000-0000-0000-0000-000000000001");
    private static readonly string LongReason = new string('x', 511) + "\U0001F331";
    private static readonly TopupRequestStatus?[] StatusFilters =
        [null, TopupRequestStatus.Pending, TopupRequestStatus.Invoiced, TopupRequestStatus.Completed,
            TopupRequestStatus.Rejected, TopupRequestStatus.Cancelled, (TopupRequestStatus)97];

    [Theory]
    [InlineData(1999, false)]
    [InlineData(2000, true)]
    [InlineData(2100, true)]
    [InlineData(2101, false)]
    [InlineData(int.MinValue, false)]
    [InlineData(int.MaxValue, false)]
    public void Invoice_period_checks_year_then_month_independently(int year, bool validYear)
    {
        var validator = new GenerateInvoicesCommandValidator();
        foreach (int month in new[] { 0, 1, 12, 13, int.MinValue, int.MaxValue })
        {
            var command = new GenerateInvoicesCommand(year, month);
            var expected = new List<Failure>();
            if (!validYear)
                expected.Add(Range("PeriodYear", "Period Year", year, 2000, 2100));
            if (month is < 1 or > 12)
                expected.Add(Range("PeriodMonth", "Period Month", month, 1, 12));

            Check(validator.Validate(command), [.. expected]);
            Assert.Equal(new GenerateInvoicesCommand(year, month), command);
        }
    }

    [Fact]
    public void Both_lists_accept_omitted_filters_and_default_to_the_first_twenty()
    {
        Assert.Equal(new int?[] { null, 0, 1, 2, 3, 4, 97 }, StatusFilters.Select(status => (int?)status));
        Assert.False(Enum.IsDefined((TopupRequestStatus)97));
        var personal = new GetMyTopupRequestsQuery();
        var operated = new GetTopupRequestsQuery();
        Assert.Equal(new GetMyTopupRequestsQuery(null, 1, 20), personal);
        Assert.Equal(new GetTopupRequestsQuery(null, null, 1, 20), operated);
        Check(new GetMyTopupRequestsQueryValidator().Validate(personal));
        Check(new GetTopupRequestsQueryValidator().Validate(operated));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void Personal_list_preserves_status_and_rejects_invalid_paging_without_correction(int page)
    {
        var validator = new GetMyTopupRequestsQueryValidator();
        foreach (int size in new[] { 0, 1, 100, 101, int.MinValue, int.MaxValue })
        {
            foreach (var status in StatusFilters)
            {
                var query = new GetMyTopupRequestsQuery(status, page, size);
                Check(validator.Validate(query), PagingFailures(page, size));
                Assert.Equal(new GetMyTopupRequestsQuery(status, page, size), query);
            }
        }
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(int.MaxValue)]
    [InlineData(int.MinValue)]
    public void Operator_list_preserves_both_filters_even_when_paging_fails(int page)
    {
        var validator = new GetTopupRequestsQueryValidator();
        string?[] tenants = [null, "", " \t\u2003", " synthetic-tenant ", new string('t', 4096)];
        foreach (int size in new[] { 0, 1, 100, 101, int.MinValue, int.MaxValue })
        {
            foreach (var tenant in tenants)
            {
                foreach (var status in StatusFilters)
                {
                    var query = new GetTopupRequestsQuery(tenant, status, page, size);
                    Check(validator.Validate(query), PagingFailures(page, size));
                    Assert.Equal(new GetTopupRequestsQuery(tenant, status, page, size), query);
                }
            }
        }
    }

    private static Failure[] PagingFailures(int page, int size)
    {
        var expected = new List<Failure>();
        if (page <= 0)
            expected.Add(Positive("PageNumber", "Page Number", page));
        if (size is < 1 or > 100)
            expected.Add(Range("PageSize", "Page Size", size, 1, 100));
        return [.. expected];
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rejection_uses_raw_utf16_length_and_allows_absent_reasons(bool hasId)
    {
        var validator = new RejectTopupRequestCommandValidator();
        var id = hasId ? RequestId : Guid.Empty;
        string?[] allowed = [null, "", " \t\n", new string('x', 511), new string('x', 512),
            new string(' ', 512), new string('x', 510) + "\U0001F331", new string('x', 511) + "\uD800"];
        string[] tooLong = [new string('x', 513), LongReason, new string(' ', 513),
            " " + new string('x', 511) + " ", new string('x', 511) + "e\u0301",
            new string('x', 512) + "\u200D", new string('x', 512) + "\uDC00"];

        foreach (var reason in allowed)
        {
            var command = new RejectTopupRequestCommand(id, reason);
            Check(validator.Validate(command), hasId ? [] : [MissingId()]);
            Assert.Equal(new RejectTopupRequestCommand(id, reason), command);
        }

        foreach (var reason in tooLong)
        {
            var command = new RejectTopupRequestCommand(id, reason);
            var length = ExcessLength(reason);
            Check(validator.Validate(command), hasId ? [length] : [MissingId(), length]);
            Assert.Equal(new RejectTopupRequestCommand(id, reason), command);
        }
    }

    [Fact]
    public Task Invoice_validator_contract() => Exercise(
        new GenerateInvoicesCommandValidator(),
        new GenerateInvoicesCommand(1999, 13), new GenerateInvoicesCommand(2050, 6),
        Range("PeriodYear", "Period Year", 1999, 2000, 2100),
        Range("PeriodMonth", "Period Month", 13, 1, 12));

    [Fact]
    public Task Personal_list_validator_contract() => Exercise(
        new GetMyTopupRequestsQueryValidator(),
        new GetMyTopupRequestsQuery((TopupRequestStatus)97, -1, 101),
        new GetMyTopupRequestsQuery((TopupRequestStatus)97, 2, 50),
        Positive("PageNumber", "Page Number", -1), Range("PageSize", "Page Size", 101, 1, 100),
        "Status");

    [Fact]
    public Task Operator_list_validator_contract() => Exercise(
        new GetTopupRequestsQueryValidator(),
        new GetTopupRequestsQuery("  ", (TopupRequestStatus)97, -1, 101),
        new GetTopupRequestsQuery("  ", (TopupRequestStatus)97, 2, 50),
        Positive("PageNumber", "Page Number", -1), Range("PageSize", "Page Size", 101, 1, 100),
        "TenantId", "Status");

    [Fact]
    public Task Rejection_validator_contract() => Exercise(
        new RejectTopupRequestCommandValidator(),
        new RejectTopupRequestCommand(Guid.Empty, LongReason), new RejectTopupRequestCommand(RequestId, null),
        MissingId(), ExcessLength(LongReason));

    private static async Task Exercise<T>(
        AbstractValidator<T> validator, T invalid, T valid,
        Failure first, Failure second, params string[] uncheckedFields) where T : class
    {
        var type = validator.GetType();
        Assert.True(type.IsPublic && type.IsSealed);
        Assert.True(typeof(T).IsPublic && typeof(T).IsSealed);
        Assert.Equal(typeof(AbstractValidator<T>), type.BaseType);
        Assert.Empty(Assert.Single(type.GetConstructors()).GetParameters());
        Assert.Contains(AssemblyScanner.FindValidatorsInAssembly(type.Assembly),
            registration => registration.InterfaceType == typeof(IValidator<T>) && registration.ValidatorType == type);
        Assert.Equal(new[] { first.Field, second.Field },
            validator.CreateDescriptor().GetMembersWithValidators().Select(group => group.Key));
        Assert.Equal(CascadeMode.Continue, validator.ClassLevelCascadeMode);
        Assert.Equal(CascadeMode.Continue, validator.RuleLevelCascadeMode);

        var token = TestContext.Current.CancellationToken;
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUI = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var name in new[] { "en-US", "ar-OM", "en-US" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
                CheckSynchronousPair(validator, invalid, valid, first, second);
                Check(await validator.ValidateAsync(invalid, token).ConfigureAwait(true), first, second);
                Check(await validator.ValidateAsync(valid, token).ConfigureAwait(true));
            }
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
            CultureInfo.CurrentUICulture = previousUI;
        }

        Check(validator.Validate(invalid, options => options.IncludeProperties(first.Field)), first);
        Check(validator.Validate(invalid, options => options.IncludeProperties(second.Field)), second);
        Check(validator.Validate(invalid, options => options.IncludeProperties(second.Field, first.Field)), first, second);
        foreach (var field in uncheckedFields)
            Check(validator.Validate(invalid, options => options.IncludeProperties(field)));
        Check(validator.Validate(invalid, options => options.IncludeRulesNotInRuleSet()), first, second);

        Assert.Throws<InvalidOperationException>(() => validator.Validate((T)null!));
        await Assert.ThrowsAsync<InvalidOperationException>(() => validator.ValidateAsync((T)null!, token)).ConfigureAwait(true);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancellation.CancelAsync().ConfigureAwait(true);
        var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync(invalid, cancellation.Token)).ConfigureAwait(true);
        Assert.Equal(cancellation.Token, canceled.CancellationToken);
        Check(await validator.ValidateAsync(valid, token).ConfigureAwait(true));

        CheckCascadeModes(validator, invalid, valid, first, second);
    }

    private static void CheckSynchronousPair<T>(AbstractValidator<T> validator, T invalid, T valid, Failure first, Failure second)
    {
        Check(validator.Validate(invalid), first, second);
        Check(validator.Validate(valid));
    }

    private static void CheckCascadeModes<T>(AbstractValidator<T> validator, T invalid, T valid, Failure first, Failure second)
    {
        validator.ClassLevelCascadeMode = CascadeMode.Stop;
        Check(validator.Validate(invalid), first);
        validator.ClassLevelCascadeMode = CascadeMode.Continue;
        validator.RuleLevelCascadeMode = CascadeMode.Stop;
        Check(validator.Validate(invalid), first, second);
        validator.ClassLevelCascadeMode = CascadeMode.Stop;
        Check(validator.Validate(invalid), first);
        Check(validator.Validate(valid));
    }

    [Fact]
    public async Task Invoice_mediation_preserves_registration_order_and_only_forwards_valid_commands()
    {
        var token = TestContext.Current.CancellationToken;
        var additional = new InlineValidator<GenerateInvoicesCommand>();
        additional.RuleFor(command => command.PeriodMonth).GreaterThan(0);
        var behavior = new ValidationBehavior<GenerateInvoicesCommand, int>(
            [new GenerateInvoicesCommandValidator(), additional]);
        var valid = new GenerateInvoicesCommand(2050, 6);
        int calls = 0;
        ValueTask<int> Next(GenerateInvoicesCommand message, CancellationToken received)
        {
            calls++;
            Assert.Same(valid, message);
            Assert.Equal(token, received);
            return ValueTask.FromResult(17);
        }

        var rejected = await Assert.ThrowsAsync<ValidationException>(async () =>
            await behavior.Handle(new GenerateInvoicesCommand(1999, 0), Next, token).ConfigureAwait(true));
        Check(new ValidationResult(rejected.Errors),
            Range("PeriodYear", "Period Year", 1999, 2000, 2100),
            Range("PeriodMonth", "Period Month", 0, 1, 12),
            Positive("PeriodMonth", "Period Month", 0));
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        await cancellation.CancelAsync();
        var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await behavior.Handle(valid, Next, cancellation.Token).ConfigureAwait(true));
        Assert.Equal(cancellation.Token, canceled.CancellationToken);
        Assert.Equal(0, calls);
        Assert.Equal(17, await behavior.Handle(valid, Next, token));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task Mediation_uses_fresh_contexts_and_stops_on_a_validator_exception()
    {
        var token = TestContext.Current.CancellationToken;
        var command = new GenerateInvoicesCommand(2025, 6);
        var observer = new InlineValidator<GenerateInvoicesCommand>();
        var failing = new InlineValidator<GenerateInvoicesCommand>();
        var fault = new InvalidOperationException("Synthetic validator fault");
        ValidationContext<GenerateInvoicesCommand>? first = null;
        observer.RuleFor(x => x.PeriodYear).Custom((_, context) => first = context);
        failing.RuleFor(x => x.PeriodYear).CustomAsync((_, context, received) =>
        {
            Assert.NotNull(first);
            Assert.NotSame(first, context);
            Assert.Same(command, context.InstanceToValidate);
            Assert.Equal(token, received);
            return Task.FromException(fault);
        });
        var behavior = new ValidationBehavior<GenerateInvoicesCommand, int>(
            [new GenerateInvoicesCommandValidator(), observer, failing]);
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await behavior.Handle(command, (_, _) => throw new InvalidOperationException("Handler ran"),
                token).ConfigureAwait(true));
        Assert.Same(fault, thrown);
    }

    [Fact]
    public async Task Mediation_rechecks_cancellation_after_the_last_result()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var final = new InlineValidator<GenerateInvoicesCommand>();
        final.RuleFor(x => x.PeriodMonth).CustomAsync((_, _, _) => cancellation.CancelAsync());
        var behavior = new ValidationBehavior<GenerateInvoicesCommand, int>(
            [new GenerateInvoicesCommandValidator(), final]);
        var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await behavior.Handle(new GenerateInvoicesCommand(2044, 3),
                (_, _) => throw new InvalidOperationException("Handler ran"),
                cancellation.Token).ConfigureAwait(true));
        Assert.Equal(cancellation.Token, canceled.CancellationToken);
    }

    [Fact]
    public async Task Empty_registration_forwards_the_original_command_and_token_immediately()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await cancellation.CancelAsync();
        var behavior = new ValidationBehavior<GenerateInvoicesCommand, int>([]);
        var invalid = new GenerateInvoicesCommand(0, 0);
        int result = await behavior.Handle(invalid, (message, received) =>
        {
            Assert.Same(invalid, message);
            Assert.Equal(cancellation.Token, received);
            return ValueTask.FromResult(7);
        }, cancellation.Token);
        Assert.Equal(7, result);
    }

    private sealed record Failure(string Field, string Label, object Value, string Code,
        params (string Key, object Value)[] Details);

    private static Failure Range(string field, string label, int value, int lower, int upper) =>
        new(field, label, value, "InclusiveBetweenValidator", ("From", lower), ("To", upper));

    private static Failure Positive(string field, string label, int value) =>
        new(field, label, value, "GreaterThanValidator", ("ComparisonValue", 0), ("ComparisonProperty", ""));

    private static Failure MissingId() => new("Id", "Id", Guid.Empty, "NotEmptyValidator");

    private static Failure ExcessLength(string reason) => new("Reason", "Reason", reason, "MaximumLengthValidator",
        ("MinLength", 0), ("MaxLength", 512), ("TotalLength", reason.Length));

    private static void Check(ValidationResult result, params Failure[] expected)
    {
        Assert.Equal(expected.Length == 0, result.IsValid);
        Assert.Collection(result.Errors, expected.Select(item => new Action<ValidationFailure>(failure =>
        {
            Assert.Equal(item.Field, failure.PropertyName);
            Assert.Equal(item.Value, failure.AttemptedValue);
            Assert.Equal(item.Code, failure.ErrorCode);
            Assert.Equal(Severity.Error, failure.Severity);
            Assert.Null(failure.CustomState);

            var arguments = new Dictionary<string, object>
            {
                ["PropertyPath"] = item.Field,
                ["PropertyName"] = item.Label,
                ["PropertyValue"] = item.Value
            };
            foreach (var (key, value) in item.Details)
                arguments.Add(key, value);
            Assert.Equal(arguments, failure.FormattedMessagePlaceholderValues);

            // Resolve native wording in the active UI culture using only the expected metadata.
            var template = ValidatorOptions.Global.LanguageManager.GetString(item.Code, CultureInfo.CurrentUICulture);
            var formatter = ValidatorOptions.Global.MessageFormatterFactory();
            foreach (var (key, value) in arguments)
                formatter.AppendArgument(key, value);
            Assert.Equal(formatter.BuildMessage(template), failure.ErrorMessage);
        })).ToArray());
    }
}
