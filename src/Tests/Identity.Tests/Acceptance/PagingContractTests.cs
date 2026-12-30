using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using FluentValidation.Results;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.GetRoles;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.GetTenantSessions;
using GhaylStack.Modules.Identity.Features.v1.Roles.GetRoles;
using GhaylStack.Modules.Identity.Features.v1.Sessions.GetTenantSessions;
using Microsoft.Extensions.Localization;
using Xunit;

namespace GhaylStack.Identity.Tests.Acceptance;

public sealed class PagingContractTests
{
    private const string NumberKey = "Validation.PageNumberMinimum";
    private const string SizeKey = "Validation.PageSizeMinimum";
    private static readonly int[] Boundaries = [int.MinValue, -1, 0, 1, 101, 201, int.MaxValue];
    private static readonly string LongText = new string('x', 8192) + "  \t/ ?\r\n ";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public static TheoryData<int?, int?> RoleCases
    {
        get
        {
            var cases = new TheoryData<int?, int?>();
            int?[] values = [null, .. Boundaries.Select(x => (int?)x)];
            foreach (var page in values)
            {
                foreach (var size in values)
                    cases.Add(page, size);
            }
            return cases;
        }
    }

    public static TheoryData<int, int, bool> SessionCases
    {
        get
        {
            var cases = new TheoryData<int, int, bool>();
            foreach (var page in Boundaries)
            {
                foreach (var size in Boundaries)
                {
                    cases.Add(page, size, true);
                    cases.Add(page, size, false);
                }
            }
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(RoleCases))]
    public async Task Roles_preserve_omissions_and_arbitrary_filters(int? page, int? size)
    {
        var texts = new LookupProbe();
        var request = new GetRolesQuery
        {
            PageNumber = page,
            PageSize = size,
            Sort = LongText,
            Search = "  %_*\t\n?  "
        };
        await CheckBoth(new GetRolesQueryValidator(texts), request, texts, page, size);
        Assert.Equal(page, request.PageNumber);
        Assert.Equal(size, request.PageSize);
        Assert.Equal(LongText, request.Sort);
        Assert.Equal("  %_*\t\n?  ", request.Search);
    }

    [Theory]
    [MemberData(nameof(SessionCases))]
    public async Task Sessions_leave_large_sizes_and_search_intact(int page, int size, bool includeInactive)
    {
        var texts = new LookupProbe();
        var request = new GetTenantSessionsQuery
        {
            PageNumber = page,
            PageSize = size,
            IncludeInactive = includeInactive,
            Search = LongText
        };
        var original = request with { };
        await CheckBoth(new GetTenantSessionsValidator(texts), request, texts, page, size);
        Assert.Equal(original, request);
    }

    [Fact]
    public async Task Defaults_pass_without_a_resource_lookup_or_a_localizer_guard()
    {
        var roles = new GetRolesQuery();
        var sessions = new GetTenantSessionsQuery();
        var texts = new LookupProbe();
        await CheckBoth(new GetRolesQueryValidator(texts), roles, texts, null, null);
        await CheckBoth(new GetTenantSessionsValidator(texts), sessions, texts, 1, 50);
        await CheckBoth(new GetTenantSessionsValidator(texts), sessions with { IncludeInactive = true }, texts, 1, 50);
        Assert.Null(roles.PageNumber);
        Assert.Null(roles.PageSize);
        Assert.Null(roles.Sort);
        Assert.Null(roles.Search);
        Assert.Equal(1, sessions.PageNumber);
        Assert.Equal(50, sessions.PageSize);
        Assert.False(sessions.IncludeInactive);
        Assert.Null(sessions.Search);
        await CheckBoth(new GetRolesQueryValidator(null!), roles, texts, null, null);
        await CheckBoth(new GetTenantSessionsValidator(null!), sessions, texts, 1, 50);
    }

    [Fact]
    public async Task Previously_constructed_validators_read_the_current_UI_culture_per_failure()
    {
        var texts = new LookupProbe();
        var roles = new GetRolesQueryValidator(texts);
        var sessions = new GetTenantSessionsValidator(texts);
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (string name in new[] { "en", "ar", "en" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
                await CheckBoth(roles, BadRoles(), texts, -1, 0);
                await CheckBoth(sessions, BadSessions(), texts, -1, 0);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public async Task Selecting_a_property_limits_both_failures_and_resource_reads()
    {
        var texts = new LookupProbe();
        await CheckSelection(new GetRolesQueryValidator(texts), BadRoles(), texts);
        await CheckSelection(new GetTenantSessionsValidator(texts), BadSessions(), texts);
    }

    [Fact]
    public async Task Cancellation_and_null_requests_stop_before_localization()
    {
        var texts = new LookupProbe();
        await CheckInterruption(new GetRolesQueryValidator(texts), BadRoles());
        await CheckInterruption(new GetTenantSessionsValidator(texts), BadSessions());
        Assert.Empty(texts.Reads);
    }

    [Fact]
    public async Task Later_requests_cannot_replace_failures_already_returned_to_a_caller()
    {
        var texts = new LookupProbe();
        var roles = new GetRolesQueryValidator(texts);
        var sessions = new GetTenantSessionsValidator(texts);
        var priorRoles = await roles.ValidateAsync(BadRoles(), Token);
        var priorSessions = await sessions.ValidateAsync(BadSessions(), Token);
        var nextRoles = await roles.ValidateAsync(new GetRolesQuery { PageSize = -8 }, Token);
        var nextSessions = await sessions.ValidateAsync(new GetTenantSessionsQuery { PageNumber = 0 }, Token);
        CheckResult(priorRoles, -1, 0);
        CheckResult(priorSessions, -1, 0);
        CheckResult(nextRoles, null, -8);
        CheckResult(nextSessions, 0, 50);
    }

    [Theory]
    [InlineData(0, 1, NumberKey)]
    [InlineData(1, -1, SizeKey)]
    public async Task Resource_exceptions_reach_the_caller_unchanged(int page, int size, string key)
    {
        var fault = new InvalidOperationException("Lookup failed");
        var texts = new LookupProbe(fault);
        await CheckFault(new GetRolesQueryValidator(texts), new GetRolesQuery { PageNumber = page, PageSize = size });
        await CheckFault(new GetTenantSessionsValidator(texts), new GetTenantSessionsQuery { PageNumber = page, PageSize = size });
        Assert.Equal(new[] { key, key, key, key }, texts.Reads);

        async Task CheckFault<T>(IValidator<T> validator, T request)
        {
            Assert.Same(fault, Assert.Throws<InvalidOperationException>(() => validator.Validate(request)));
            var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                validator.ValidateAsync(request, Token)).ConfigureAwait(true);
            Assert.Same(fault, thrown);
        }
    }

    [Fact]
    public async Task Shared_instances_keep_simultaneous_request_values_and_languages_separate()
    {
        var texts = new LookupProbe();
        var roles = new GetRolesQueryValidator(texts);
        var sessions = new GetTenantSessionsValidator(texts);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var requests = Enumerable.Range(1, 24).Select(async i =>
        {
            await start.Task.WaitAsync(Token).ConfigureAwait(true);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(i % 2 == 0 ? "ar" : "en");
            int page = i % 3 == 0 ? -i : i;
            int size = i % 4 == 0 ? -i : i;
            var roleRequest = new GetRolesQuery { PageNumber = page, PageSize = size };
            var sessionRequest = new GetTenantSessionsQuery { PageNumber = page, PageSize = size };
            CheckResult(await roles.ValidateAsync(roleRequest, Token).ConfigureAwait(true), page, size);
            CheckResult(await sessions.ValidateAsync(sessionRequest, Token).ConfigureAwait(true), page, size);
        }).ToArray();
        start.SetResult();
        await Task.WhenAll(requests);
        Assert.Equal(16, texts.Reads.Count(key => key == NumberKey));
        Assert.Equal(12, texts.Reads.Count(key => key == SizeKey));
    }

    private static GetRolesQuery BadRoles() => new() { PageNumber = -1, PageSize = 0 };
    private static GetTenantSessionsQuery BadSessions() => new() { PageNumber = -1, PageSize = 0 };

    private static void CheckSynchronous<T>(IValidator<T> validator, T request, LookupProbe texts, int? page, int? size)
    {
        Assert.Empty(texts.Reads);
        CheckReads(validator.Validate(request), texts, page, size);
    }

    private static async Task CheckBoth<T>(IValidator<T> validator, T request, LookupProbe texts, int? page, int? size)
    {
        CheckSynchronous(validator, request, texts, page, size);
        CheckReads(await validator.ValidateAsync(request, Token).ConfigureAwait(true), texts, page, size);
    }

    private static async Task CheckSelection<T>(IValidator<T> validator, T request, LookupProbe texts)
    {
        foreach (string field in new[] { "PageNumber", "PageSize", "Search" })
        {
            int? page = field == "PageNumber" ? -1 : null;
            int? size = field == "PageSize" ? 0 : null;
            CheckReads(validator.Validate(request, o => o.IncludeProperties(field)), texts, page, size);
            var result = await validator.ValidateAsync(request, o => o.IncludeProperties(field), Token).ConfigureAwait(true);
            CheckReads(result, texts, page, size);
        }
    }

    private static async Task CheckInterruption<T>(IValidator<T> validator, T request) where T : class
    {
        var cancelled = new CancellationToken(canceled: true);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            validator.ValidateAsync(request, cancelled)).ConfigureAwait(true);
        Assert.Equal(cancelled, error.CancellationToken);
        var native = new InlineValidator<T>();
        var expected = Record.Exception(() => native.Validate((T)null!));
        Assert.NotNull(expected);
        var actual = Assert.Throws(expected.GetType(), () => validator.Validate(null!));
        Assert.Equal(expected.Message, actual.Message);
        var asyncFailure = await Assert.ThrowsAsync(expected.GetType(), () =>
            validator.ValidateAsync(null!, Token)).ConfigureAwait(true);
        Assert.Equal(expected.Message, asyncFailure.Message);
    }

    private static void CheckReads(ValidationResult result, LookupProbe texts, int? page, int? size)
    {
        CheckResult(result, page, size);
        var keys = new List<string>();
        if (page < 1) keys.Add(NumberKey);
        if (size < 1) keys.Add(SizeKey);
        Assert.Equal(keys, texts.Reads);
        texts.Reads.Clear();
    }

    private static void CheckResult(ValidationResult result, int? page, int? size)
    {
        var checks = new List<Action<ValidationFailure>>();
        if (page < 1) checks.Add(f => Minimum(f, "PageNumber", page.Value, NumberKey));
        if (size < 1) checks.Add(f => Minimum(f, "PageSize", size.Value, SizeKey));
        Assert.Equal(checks.Count == 0, result.IsValid);
        Assert.Collection(result.Errors, checks.ToArray());
    }

    private static void Minimum(ValidationFailure failure, string field, int attempted, string key)
    {
        Assert.Equal(field, failure.PropertyName);
        Assert.Equal("GreaterThanOrEqualValidator", failure.ErrorCode);
        Assert.Equal(attempted, failure.AttemptedValue);
        Assert.Equal(Severity.Error, failure.Severity);
        Assert.Null(failure.CustomState);
        Assert.Equal($"{CultureInfo.CurrentUICulture.Name}|{key}", failure.ErrorMessage);
        var values = failure.FormattedMessagePlaceholderValues;
        Assert.Equal(1, values["ComparisonValue"]);
        Assert.Equal(field == "PageNumber" ? "Page Number" : "Page Size", values["PropertyName"]);
        Assert.Equal(attempted, values["PropertyValue"]);
        Assert.Equal(field, values["PropertyPath"]);
    }

    private sealed class LookupProbe(Exception? fault = null) : IStringLocalizer<SharedResources>
    {
        public ConcurrentQueue<string> Reads { get; } = new();

        public LocalizedString this[string name]
        {
            get
            {
                Reads.Enqueue(name);
                if (fault is not null) throw fault;
                return new LocalizedString(name, $"{CultureInfo.CurrentUICulture.Name}|{name}");
            }
        }

        public LocalizedString this[string name, params object[] arguments] =>
            throw new NotSupportedException("A paging failure must use the unformatted resource.");

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) =>
            throw new NotSupportedException("A paging failure must request one resource.");
    }
}
