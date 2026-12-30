using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Claims;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Auditing;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Contracts.Authorization;
using GhaylStack.Modules.Auditing.Contracts.Dtos;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAudits;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditsByCorrelation;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditsByTrace;
using GhaylStack.Modules.Auditing.Contracts.v1.GetExceptionAudits;
using GhaylStack.Modules.Auditing.Contracts.v1.GetSecurityAudits;
using GhaylStack.Modules.Auditing.Features.v1.GetAudits;
using GhaylStack.Modules.Auditing.Features.v1.GetAuditsByCorrelation;
using GhaylStack.Modules.Auditing.Features.v1.GetAuditsByTrace;
using GhaylStack.Modules.Auditing.Features.v1.GetExceptionAudits;
using GhaylStack.Modules.Auditing.Features.v1.GetSecurityAudits;
using GhaylStack.Modules.Auditing.Persistence;
using GhaylStack.Modules.Identity.Contracts.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace Auditing.Tests.Acceptance;

public sealed class AuditProjectionContractTests
{
    private const string Home = "acme";
    private const string Other = "globex";
    private const string Trace = "tr-19";
    private const string Correlation = "co-42";
    private static readonly DateTime End = new(2026, 9, 10, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Guid ActorId = Guid.Parse("a1be8d1f-70aa-4fd1-a5ec-c59e2c01b615");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public enum Path { General, CorrelationKey, TraceKey, Security, Exceptions }

    [Theory]
    [InlineData(Path.General)]
    [InlineData(Path.CorrelationKey)]
    [InlineData(Path.TraceKey)]
    [InlineData(Path.Security)]
    [InlineData(Path.Exceptions)]
    public async Task Summaries_preserve_all_fields_and_nullable_values_without_tracking(Path path)
    {
        using var scope = new Scope();
        var full = Row(End);
        full.Tags = 0x3_4000_0009L;
        var sparse = Row(End.AddMinutes(-5));
        if (path == Path.Exceptions)
        {
            full.EventType = sparse.EventType = (int)AuditEventType.Exception;
        }
        else if (path != Path.Security)
        {
            full.EventType = -7123;
            sparse.EventType = 18923;
        }
        sparse.UserId = sparse.UserName = sparse.Source = sparse.RequestId = null;
        if (path != Path.TraceKey) sparse.TraceId = null;
        if (path != Path.CorrelationKey) sparse.CorrelationId = null;
        sparse.Tags = 0;
        await scope.Seed(full, sparse);

        var rows = await scope.Read(path);
        Assert.Equal(2, rows.Count);
        var first = Assert.Single(rows, row => row.Id == full.Id);
        var second = Assert.Single(rows, row => row.Id == sparse.Id);
        Assert.NotSame(first, second);
        AssertFields(full, first);
        AssertFields(sparse, second);
        Assert.Empty(scope.Db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(Home)]
    [InlineData("ACME")]
    public async Task Local_scope_never_needs_a_grant_or_relaxes_the_tenant_filter(string? requestedTenant)
    {
        using var scope = new Scope();
        var own = Row(End);
        await scope.Seed(own, Row(End, Other));
        var page = await scope.List.Handle(new() { TenantId = requestedTenant }, Token);
        Assert.Equal(1L, page.TotalCount);
        AssertFields(own, Assert.Single(page.Items));
        Assert.Empty(scope.Access.Calls);
    }

    [Fact]
    public async Task Cross_tenant_denial_is_localized_and_uses_the_callers_identity_and_token()
    {
        using var scope = new Scope();
        var pending = scope.List.Handle(new() { TenantId = Other }, Token);
        var denied = await Assert.ThrowsAsync<ForbiddenException>(() => pending.AsTask());
        Assert.Equal("Error.Auditing.CrossTenantAccessForbidden", denied.MessageKey);
        Assert.Equal((ActorId.ToString("D"), AuditingPermissions.AuditTrails.ViewCrossTenant, Token),
            Assert.Single(scope.Access.Calls));
    }

    [Fact]
    public async Task Permission_fault_is_not_swallowed_or_replaced()
    {
        using var scope = new Scope();
        var failure = new InvalidOperationException("permission store unavailable");
        scope.Access.Failure = failure;
        var pending = scope.List.Handle(new() { TenantId = Other }, Token);
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => pending.AsTask());
        Assert.Same(failure, thrown);
    }

    [Fact]
    public async Task Cross_tenant_grant_is_limited_to_the_exact_target_and_only_this_request()
    {
        using var scope = new Scope();
        var own = Row(End);
        var abroad = Row(End.AddSeconds(-1), Other);
        await scope.Seed(own, abroad, Row(End, Other + "-annex"), Row(End, "GLOBEX"));
        scope.Access.Allowed = true;

        var page = await scope.List.Handle(new() { TenantId = Other }, Token);
        AssertFields(abroad, Assert.Single(page.Items));
        Assert.Equal(1L, page.TotalCount);
        var localPage = await scope.List.Handle(new(), Token);
        AssertFields(own, Assert.Single(localPage.Items));
        Assert.Equal((ActorId.ToString("D"), AuditingPermissions.AuditTrails.ViewCrossTenant, Token),
            Assert.Single(scope.Access.Calls));
        Assert.Empty(scope.Db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(Path.CorrelationKey, Correlation)]
    [InlineData(Path.TraceKey, Trace)]
    public async Task Key_reads_are_exact_tenant_scoped_unpaged_and_oldest_first(Path path, string key)
    {
        using var scope = new Scope();
        var history = Enumerable.Range(0, 217).Select(day => Row(End.AddDays(day - 216))).ToArray();
        var suffix = Row(End);
        suffix.CorrelationId += "-suffix";
        suffix.TraceId += "-suffix";
        var swapped = Row(End);
        swapped.TraceId = Correlation;
        swapped.CorrelationId = Trace;
        var foreign = Row(End, Other);
        var isolated = Row(End, Other);
        isolated.TraceId = isolated.CorrelationId = "foreign-only";
        await scope.Seed([.. history.Reverse(), suffix, swapped, foreign, isolated]);

        AssertOrder(history, await scope.ByKey(path, key));
        AssertOrder([suffix], await scope.ByKey(path, key + "-suffix"));
        Assert.Empty(await scope.ByKey(path, key + " "));
        Assert.Empty(await scope.ByKey(path, "foreign-only"));
        Assert.Empty(await scope.ByKey(path, "missing"));
        Assert.Empty(scope.Db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(Path.CorrelationKey, Correlation)]
    [InlineData(Path.TraceKey, Trace)]
    public async Task Key_bounds_are_optional_and_inclusive_without_an_implicit_window(Path path, string key)
    {
        using var scope = new Scope();
        var before = Row(End.AddTicks(-1));
        var at = Row(End);
        var after = Row(End.AddTicks(1));
        await scope.Seed(after, before, at);
        AssertOrder([at, after], await scope.ByKey(path, key, from: End));
        AssertOrder([before, at], await scope.ByKey(path, key, to: End));
        AssertOrder([at], await scope.ByKey(path, key, End, End));
        Assert.Empty(await scope.ByKey(path, key, End, before.OccurredAtUtc));
    }

    [Theory]
    [InlineData(null, null, 0, 50)]
    [InlineData(-1, -1, 0, 50)]
    [InlineData(0, 0, 0, 50)]
    [InlineData(2, 1, 2, 1)]
    [InlineData(3, 200, 3, 200)]
    [InlineData(1, 201, 1, 50)]
    [InlineData(230, 20, 230, 0)]
    public async Task Security_slices_only_filtered_events_in_newest_first_order(
        int? skip, int? take, int start, int length)
    {
        using var scope = new Scope();
        var history = Enumerable.Range(0, 212).Select(i => Row(End.AddDays(-i))).ToArray();
        var unrelated = Row(End.AddHours(1));
        unrelated.EventType = (int)AuditEventType.Exception;
        await scope.Seed([.. history.Reverse(), unrelated, Row(End.AddHours(2), Other)]);
        var rows = await new GetSecurityAuditsQueryHandler(scope.Db)
            .Handle(new() { Skip = skip, Take = take, TenantId = Other }, Token);
        AssertOrder(history.Skip(start).Take(length), rows);
        Assert.Empty(scope.Db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Security_user_and_time_filters_preserve_spaces_and_include_endpoints()
    {
        using var scope = new Scope();
        var first = Row(End.AddDays(-120));
        var middle = Row(End.AddTicks(-1));
        var last = Row(End);
        var otherEvent = Row(End);
        otherEvent.EventType = (int)AuditEventType.Exception;
        first.UserId = last.UserId = otherEvent.UserId = " user-5 ";
        await scope.Seed(first, middle, last, otherEvent, Row(End, Other));

        var handler = new GetSecurityAuditsQueryHandler(scope.Db);
        var exact = await handler.Handle(new()
        {
            Action = SecurityAction.None, UserId = " user-5 ", FromUtc = first.OccurredAtUtc,
            ToUtc = End, TenantId = Other
        }, Token);
        AssertOrder([last, first], exact);
        AssertOrder([last, middle], await handler.Handle(new() { UserId = " ", FromUtc = middle.OccurredAtUtc }, Token));
        AssertOrder([middle, first], await handler.Handle(new() { ToUtc = middle.OccurredAtUtc }, Token));
        AssertOrder([middle], await handler.Handle(new() { FromUtc = middle.OccurredAtUtc, ToUtc = middle.OccurredAtUtc }, Token));
        Assert.Empty(await handler.Handle(new() { FromUtc = End, ToUtc = first.OccurredAtUtc }, Token));
    }


    [Fact]
    public async Task General_filters_must_all_hold_and_any_selected_tag_bit_is_sufficient()
    {
        using var scope = new Scope();
        var rows = Enumerable.Range(0, 8).Select(i => Row(End.AddMinutes(-i))).ToArray();
        rows[0].Tags = 8;
        rows[1].Tags = 2;
        rows[2].EventType = (int)AuditEventType.Exception;
        rows[3].Severity = 250;
        rows[4].Source += " ";
        rows[5].TraceId += " ";
        rows[6].CorrelationId += " ";
        rows[7].UserId += " ";
        await scope.Seed(rows);

        var query = new GetAuditsQuery
        {
            EventType = AuditEventType.Security, Severity = (AuditSeverity)251, Tags = (AuditTag)9,
            Source = rows[0].Source, TraceId = Trace, CorrelationId = Correlation, UserId = rows[0].UserId
        };
        AssertOrder([rows[0]], (await scope.List.Handle(query, Token)).Items);
        query.ExcludeEventType = AuditEventType.Security;
        Assert.Empty((await scope.List.Handle(query, Token)).Items);
        query.EventType = null;
        AssertOrder([rows[2]], (await scope.List.Handle(query, Token)).Items);

        var unrestricted = await scope.List.Handle(new()
        {
            Source = " ", TraceId = " ", CorrelationId = " ", UserId = " ", Search = " ", Tags = (AuditTag)0
        }, Token);
        AssertOrder(rows, unrestricted.Items);
        AssertOrder([rows[4]], (await scope.List.Handle(new() { Source = rows[4].Source }, Token)).Items);
    }

    [Fact]
    public async Task Alternate_provider_search_preserves_like_wildcards_and_matches_three_text_sources()
    {
        using var scope = new Scope();
        var payload = Row(End);
        payload.PayloadJson = "{\"label\":\"a-mark7xyzYX-z\"}";
        var name = Row(End.AddMinutes(-1));
        name.UserName = "operator mark8YX.";
        var source = Row(End.AddMinutes(-2));
        source.Source = "the mark-9YX feed";
        var shortText = Row(End.AddMinutes(-3));
        shortText.UserName = "markYX";
        shortText.TraceId = "mark8YX";
        await scope.Seed(name, source, shortText, payload);

        var result = await scope.List.Handle(new() { Search = "mark_%YX" }, Token);
        AssertOrder([payload, name, source], result.Items);
        Assert.Equal(3L, result.TotalCount);
        Assert.Empty(scope.Db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task General_window_uses_the_supplied_clock_and_clamps_an_early_start_to_ninety_days()
    {
        using var scope = new Scope();
        var end = Row(End);
        var week = Row(End.AddDays(-7));
        var earlier = Row(week.OccurredAtUtc.AddTicks(-1));
        var oldest = Row(End.AddDays(-90));
        var tooEarly = Row(oldest.OccurredAtUtc.AddTicks(-1));
        var future = Row(End.AddTicks(1));
        await scope.Seed(tooEarly, oldest, earlier, week, end, future);

        AssertOrder([end, week], (await scope.List.Handle(new(), Token)).Items);
        var widest = await scope.List.Handle(new() { FromUtc = End.AddYears(-1), ToUtc = End }, Token);
        AssertOrder([end, week, earlier, oldest], widest.Items);
        var single = await scope.List.Handle(new()
        {
            FromUtc = DateTime.SpecifyKind(week.OccurredAtUtc, DateTimeKind.Unspecified),
            ToUtc = week.OccurredAtUtc.ToLocalTime()
        }, Token);
        AssertOrder([week], single.Items);
        var reversed = await scope.List.Handle(new() { FromUtc = End, ToUtc = week.OccurredAtUtc }, Token);
        Assert.Empty(reversed.Items);
    }

    [Fact]
    public async Task Early_end_saturates_the_default_and_maximum_windows_at_utc_minimum()
    {
        using var scope = new Scope();
        var minimum = Row(DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc));
        var near = Row(minimum.OccurredAtUtc.AddDays(3));
        await scope.Seed(minimum, near, Row(near.OccurredAtUtc.AddTicks(1)));
        var page = await scope.List.Handle(new() { ToUtc = near.OccurredAtUtc }, Token);
        AssertOrder([near, minimum], page.Items);
    }

    [Theory]
    [InlineData(null, null, 1, 20, 11)]
    [InlineData(-7, 0, 1, 1, 205)]
    [InlineData(2, 100, 2, 100, 3)]
    [InlineData(int.MaxValue, 101, 3, 100, 3)]
    public async Task General_paging_counts_matches_then_clamps_page_and_size(
        int? number, int? size, int page, int expectedSize, int totalPages)
    {
        using var scope = new Scope();
        var history = Enumerable.Range(0, 205).Select(i => Row(End.AddMinutes(-i))).ToArray();
        var unrelated = Row(End);
        unrelated.UserId = "elsewhere";
        await scope.Seed([.. history.Reverse(), unrelated, Row(End, Other)]);
        var result = await scope.List.Handle(new()
        {
            PageNumber = number, PageSize = size, Sort = "OccurredAtUtc asc", UserId = history[0].UserId
        }, Token);

        Assert.Equal(205L, result.TotalCount);
        Assert.Equal(totalPages, result.TotalPages);
        Assert.Equal(page, result.PageNumber);
        Assert.Equal(expectedSize, result.PageSize);
        Assert.Equal(page > 1, result.HasPrevious);
        Assert.Equal(page < totalPages, result.HasNext);
        AssertOrder(history.Skip((page - 1) * expectedSize).Take(expectedSize), result.Items);
    }

    [Fact]
    public async Task Missing_page_has_zero_pages_and_no_navigation()
    {
        using var scope = new Scope();
        var result = await scope.List.Handle(new() { PageNumber = 22 }, Token);
        Assert.Empty(result.Items);
        Assert.Equal(0L, result.TotalCount);
        Assert.Equal(0, result.TotalPages);
        Assert.Equal(1, result.PageNumber);
        Assert.False(result.HasNext);
        Assert.False(result.HasPrevious);
    }

    [Theory]
    [InlineData(Path.General)]
    [InlineData(Path.CorrelationKey)]
    [InlineData(Path.TraceKey)]
    [InlineData(Path.Security)]
    public async Task Null_query_is_an_asynchronous_argument_failure(Path path)
    {
        using var scope = new Scope();
        var pending = scope.Invoke(path, Token, nullQuery: true);
        var failure = await Assert.ThrowsAsync<ArgumentNullException>(() => pending);
        Assert.Equal("query", failure.ParamName);
        Assert.Empty(scope.Access.Calls);
    }

    [Theory]
    [InlineData(Path.General)]
    [InlineData(Path.CorrelationKey)]
    [InlineData(Path.TraceKey)]
    [InlineData(Path.Security)]
    public async Task Pre_cancelled_calls_do_not_return_rows_or_run_permission_checks(Path path)
    {
        using var scope = new Scope();
        await scope.Seed(Row(End));
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await source.CancelAsync();
        var pending = scope.Invoke(path, source.Token, target: Other);
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(source.Token, failure.CancellationToken);
        Assert.Empty(scope.Access.Calls);
        Assert.Empty(scope.Db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(Path.General)]
    [InlineData(Path.CorrelationKey)]
    [InlineData(Path.TraceKey)]
    [InlineData(Path.Security)]
    [InlineData(Path.Exceptions)]
    public async Task Postgres_read_selects_only_summary_columns_and_propagates_command_failure(Path path)
    {
        var probe = new CommandProbe();
        using var scope = new Scope(probe);
        var pending = scope.Invoke(path, Token);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => pending);
        Assert.Same(probe.Failure, failure);
        Assert.Equal(path == Path.General ? 2 : 1, probe.Commands.Count);
        Assert.All(probe.Commands, command => Assert.Equal(Token, command.Token));

        var sql = probe.Commands[^1].Sql;
        AssertProjection(sql);
        Assert.Contains("ORDER BY ", sql, StringComparison.Ordinal);
        var order = sql.Split("ORDER BY ", StringSplitOptions.None)[1].Split('\n')[0];
        Assert.Contains("OCCURREDATUTC", order, StringComparison.Ordinal);
        Assert.DoesNotContain(",", order, StringComparison.Ordinal);
        if (path is Path.CorrelationKey or Path.TraceKey)
        {
            var key = path == Path.TraceKey ? Trace : Correlation;
            Assert.Contains(key, probe.Commands[^1].Values);
            Assert.DoesNotContain(" DESC", order, StringComparison.Ordinal);
            Assert.DoesNotContain("LIMIT", sql, StringComparison.Ordinal);
            Assert.DoesNotContain("OFFSET", sql, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(" DESC", order, StringComparison.Ordinal);
            Assert.Contains("LIMIT", sql, StringComparison.Ordinal);
        }

        Assert.Empty(scope.Db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Security_action_translates_to_a_case_insensitive_json_text_fragment()
    {
        var probe = new CommandProbe();
        using var scope = new Scope(probe);
        var pending = new GetSecurityAuditsQueryHandler(scope.Db).Handle(new()
        {
            Action = SecurityAction.TokenIssued, Skip = 3, Take = 8, UserId = " user-5 "
        }, Token);
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => pending.AsTask());
        Assert.Same(probe.Failure, thrown);
        var command = Assert.Single(probe.Commands);
        AssertProjection(command.Sql);
        Assert.Contains("PAYLOADJSON", command.Sql, StringComparison.Ordinal);
        Assert.Contains("TEXT", command.Sql, StringComparison.Ordinal);
        Assert.Contains("ILIKE", command.Sql, StringComparison.Ordinal);
        Assert.Contains("OFFSET", command.Sql, StringComparison.Ordinal);
        Assert.Contains("%\"action\": \"TokenIssued\"%", command.Values);
        Assert.Contains(" user-5 ", command.Values);
        Assert.Equal(Token, command.Token);
    }

    [Fact]
    public async Task General_search_translates_for_both_count_and_page_and_honors_large_page_bounds()
    {
        var probe = new CommandProbe { Count = (long)int.MaxValue * 100 + 1, EmptyPage = true };
        using var scope = new Scope(probe);
        var page = await scope.List.Handle(new()
        {
            Search = "mark_%YX", PageNumber = int.MaxValue, PageSize = 100
        }, Token);
        Assert.Equal(probe.Count, page.TotalCount);
        Assert.Equal(int.MaxValue, page.TotalPages);
        Assert.Equal(1_000_000, page.PageNumber);
        Assert.Empty(page.Items);
        Assert.Equal(2, probe.Commands.Count);
        Assert.All(probe.Commands, command =>
        {
            Assert.Equal(Token, command.Token);
            Assert.Contains("PAYLOADJSON", command.Sql, StringComparison.Ordinal);
            Assert.Contains("TEXT", command.Sql, StringComparison.Ordinal);
            Assert.Contains("SOURCE", command.Sql, StringComparison.Ordinal);
            Assert.Contains("USERNAME", command.Sql, StringComparison.Ordinal);
            Assert.Equal(3, command.Sql.Split("ILIKE", StringSplitOptions.None).Length - 1);
            Assert.Contains("%mark_%YX%", command.Values);
        });
        Assert.Contains("COUNT(", probe.Commands[0].Sql, StringComparison.Ordinal);
        AssertProjection(probe.Commands[1].Sql);
        Assert.Contains(99_999_900, probe.Commands[1].Values);
    }

    [Fact]
    public async Task Failed_count_stops_before_page_execution()
    {
        var probe = new CommandProbe { FailCount = true };
        using var scope = new Scope(probe);
        var pending = scope.List.Handle(new(), Token);
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => pending.AsTask());
        Assert.Same(probe.Failure, thrown);
        var command = Assert.Single(probe.Commands);
        Assert.Contains("COUNT(", command.Sql, StringComparison.Ordinal);
        Assert.Equal(Token, command.Token);
    }

    [Fact]
    public async Task Security_action_on_an_unsupported_provider_cannot_fall_back_to_local_filtering()
    {
        using var scope = new Scope();
        var row = Row(End);
        row.PayloadJson = "{\"action\": \"TokenIssued\"}";
        await scope.Seed(row);
        var pending = new GetSecurityAuditsQueryHandler(scope.Db)
            .Handle(new() { Action = SecurityAction.TokenIssued }, Token);
        var failure = await Record.ExceptionAsync(() => pending.AsTask());
        Assert.True(failure is InvalidOperationException or NotSupportedException);
        Assert.Empty(scope.Db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(Path.CorrelationKey)]
    [InlineData(Path.TraceKey)]
    public async Task Direct_key_requests_match_null_values_without_http_validation(Path path)
    {
        using var scope = new Scope();
        var missingTrace = Row(End);
        var missingCorrelation = Row(End.AddTicks(-1));
        missingTrace.TraceId = null;
        missingCorrelation.CorrelationId = null;
        await scope.Seed(missingTrace, missingCorrelation, Row(End));
        var result = await scope.ByKey(path, null!);
        var expected = path == Path.TraceKey ? missingTrace : missingCorrelation;
        AssertFields(expected, Assert.Single(result));
    }

    [Fact]
    public async Task Exception_consumer_projects_only_local_matching_records_in_descending_order()
    {
        using var scope = new Scope();
        var older = Row(End.AddDays(-1));
        var newer = Row(End);
        var foreign = Row(End, Other);
        var wrongSeverity = Row(End);
        older.EventType = newer.EventType = foreign.EventType = wrongSeverity.EventType = (int)AuditEventType.Exception;
        wrongSeverity.Severity = 0;
        await scope.Seed(older, newer, foreign, wrongSeverity, Row(End));

        var rows = await new GetExceptionAuditsQueryHandler(scope.Db).Handle(new()
        {
            FromUtc = older.OccurredAtUtc, ToUtc = End, Severity = (AuditSeverity)251, Skip = -1, Take = 2
        }, Token);
        AssertOrder([newer, older], rows);
        Assert.Empty(scope.Db.ChangeTracker.Entries());
    }

    private static void AssertOrder(IEnumerable<AuditRecord> expected, IEnumerable<AuditSummaryDto> actual) =>
        Assert.Equal(expected.Select(row => row.Id), actual.Select(row => row.Id));

    private static void AssertProjection(string sql)
    {
        string[] fields = ["ID", "OCCURREDATUTC", "TENANTID", "USERID", "USERNAME", "TRACEID", "CORRELATIONID",
            "REQUESTID", "SOURCE", "EVENTTYPE", "SEVERITY", "TAGS"];
        var selection = sql.Split("FROM ", StringSplitOptions.None)[0];
        Assert.DoesNotContain("PAYLOADJSON", selection, StringComparison.Ordinal);
        Assert.DoesNotContain("RECEIVEDATUTC", selection, StringComparison.Ordinal);
        Assert.DoesNotContain("SPANID", selection, StringComparison.Ordinal);
        var columns = selection.Split(',');
        Assert.Equal(fields.Length, columns.Length);
        Assert.All(fields, field => Assert.Single(columns, name => name.Contains("." + field, StringComparison.Ordinal)));
        Assert.Contains("WHERE ", sql, StringComparison.Ordinal);
        var predicate = sql.Split("WHERE ", StringSplitOptions.None)[1];
        Assert.Contains("TENANTID", predicate, StringComparison.Ordinal);
    }

    private static void AssertFields(AuditRecord record, AuditSummaryDto result)
    {
        Assert.Equal(record.Id, result.Id);
        Assert.Equal(record.TenantId, result.TenantId);
        Assert.Equal(record.OccurredAtUtc, result.OccurredAtUtc);
        Assert.Equal(record.UserId, result.UserId);
        Assert.Equal(record.UserName, result.UserName);
        Assert.Equal(record.TraceId, result.TraceId);
        Assert.Equal(record.CorrelationId, result.CorrelationId);
        Assert.Equal(record.RequestId, result.RequestId);
        Assert.Equal(record.Source, result.Source);
        Assert.Equal(record.EventType, (int)result.EventType);
        Assert.Equal((int)record.Severity, (int)result.Severity);
        Assert.Equal(unchecked((int)record.Tags), (int)result.Tags);
    }

    private static AuditRecord Row(DateTime at, string tenant = Home) => new()
    {
        Id = Guid.NewGuid(), TenantId = tenant, OccurredAtUtc = at, ReceivedAtUtc = at.AddMinutes(3),
        UserId = "user-5", UserName = "Sample operator", TraceId = Trace, CorrelationId = Correlation,
        RequestId = "req-7", Source = "alpha", SpanId = "span-11", PayloadJson = "{\"label\":\"quartz\"}",
        EventType = (int)AuditEventType.Security, Severity = 251, Tags = 0x4000_0009L
    };

    private sealed class Scope : IDisposable
    {
        private readonly DbContextOptions<AuditDbContext> _options;
        private readonly NpgsqlConnection? _connection;
        public AuditDbContext Db { get; }
        public Permissions Access { get; } = new();
        public GetAuditsQueryHandler List { get; }

        public Scope(CommandProbe? probe = null)
        {
            var builder = new DbContextOptionsBuilder<AuditDbContext>();
            if (probe is null)
            {
                _options = builder.UseInMemoryDatabase(Guid.NewGuid().ToString(), new InMemoryDatabaseRoot()).Options;
            }
            else
            {
                _connection = new NpgsqlConnection();
                _options = builder.UseNpgsql(_connection).AddInterceptors(new OfflineConnection(), probe).Options;
            }
            Db = Open(Home);
            List = new GetAuditsQueryHandler(Db, new Actor(), Access, new Clock());
        }

        private AuditDbContext Open(string tenant) =>
            new(new Tenancy(tenant), _options, Options.Create(new DatabaseOptions()), new Host());

        public async Task Seed(params AuditRecord[] rows)
        {
            foreach (var group in rows.GroupBy(row => row.TenantId))
            {
                using var writer = Open(group.Key!);
                writer.AuditRecords.AddRange(group);
                await writer.SaveChangesAsync(Token).ConfigureAwait(false);
            }
        }

        public ValueTask<IReadOnlyList<AuditSummaryDto>> ByKey(
            Path path, string key, DateTime? from = null, DateTime? to = null) =>
            path switch
            {
                Path.CorrelationKey => new GetAuditsByCorrelationQueryHandler(Db)
                    .Handle(new() { CorrelationId = key, FromUtc = from, ToUtc = to }, Token),
                Path.TraceKey => new GetAuditsByTraceQueryHandler(Db)
                    .Handle(new() { TraceId = key, FromUtc = from, ToUtc = to }, Token),
                _ => throw new ArgumentOutOfRangeException(nameof(path))
            };

        public async Task<IReadOnlyCollection<AuditSummaryDto>> Read(Path path) => path switch
        {
            Path.General => (await List.Handle(new(), Token).ConfigureAwait(false)).Items,
            Path.CorrelationKey => await ByKey(path, Correlation).ConfigureAwait(false),
            Path.TraceKey => await ByKey(path, Trace).ConfigureAwait(false),
            Path.Security => await new GetSecurityAuditsQueryHandler(Db).Handle(new(), Token).ConfigureAwait(false),
            Path.Exceptions => await new GetExceptionAuditsQueryHandler(Db).Handle(new(), Token).ConfigureAwait(false),
            _ => throw new ArgumentOutOfRangeException(nameof(path))
        };

        // Do not wrap the call in an async method. A synchronous throw must fail the contract.
        public Task Invoke(Path path, CancellationToken token, bool nullQuery = false, string? target = null) =>
            path switch
            {
                Path.General => List.Handle(nullQuery ? null! : new() { TenantId = target }, token).AsTask(),
                Path.TraceKey => new GetAuditsByTraceQueryHandler(Db)
                    .Handle(nullQuery ? null! : new() { TraceId = Trace }, token).AsTask(),
                Path.CorrelationKey => new GetAuditsByCorrelationQueryHandler(Db)
                    .Handle(nullQuery ? null! : new() { CorrelationId = Correlation }, token).AsTask(),
                Path.Security => new GetSecurityAuditsQueryHandler(Db)
                    .Handle(nullQuery ? null! : new(), token).AsTask(),
                Path.Exceptions => new GetExceptionAuditsQueryHandler(Db).Handle(new(), token).AsTask(),
                _ => throw new ArgumentOutOfRangeException(nameof(path))
            };

        public void Dispose()
        {
            Db.Dispose();
            _connection?.Dispose();
        }
    }

    // Exercise the real Npgsql translator. The connection has no configured endpoint.
    private sealed class OfflineConnection : DbConnectionInterceptor
    {
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(InterceptionResult.Suppress());
    }

    private sealed class CommandProbe : DbCommandInterceptor
    {
        public long Count { get; init; } = 1;
        public bool FailCount { get; init; }
        public bool EmptyPage { get; init; }
        public InvalidOperationException Failure { get; } = new("Stopped before executing SQL");
        public List<(string Sql, object?[] Values, CancellationToken Token)> Commands { get; } = [];

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            var sql = command.CommandText.Replace("\"", "", StringComparison.Ordinal)
                .Replace("_", "", StringComparison.Ordinal).ToUpperInvariant();
            var values = command.Parameters.Cast<DbParameter>().Select(parameter => parameter.Value).ToArray();
            Commands.Add((sql, values, cancellationToken));
            var countQuery = sql.Contains("COUNT(", StringComparison.Ordinal);
            if (countQuery ? !FailCount : EmptyPage)
            {
                using var table = new DataTable { Locale = CultureInfo.InvariantCulture };
                if (countQuery)
                {
                    table.Columns.Add("count", typeof(long));
                    table.Rows.Add(Count);
                }
                return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(table.CreateDataReader()));
            }

            return ValueTask.FromException<InterceptionResult<DbDataReader>>(Failure);
        }
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(End);
    }

    private sealed class Tenancy(string tenant) : IMultiTenantContextAccessor<AppTenantInfo>
    {
        public IMultiTenantContext<AppTenantInfo> MultiTenantContext { get; } =
            new MultiTenantContext<AppTenantInfo>(new AppTenantInfo(tenant, tenant));

        IMultiTenantContext IMultiTenantContextAccessor.MultiTenantContext => MultiTenantContext;
    }

    private sealed class Host : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "AuditAcceptance";
        public string ContentRootPath { get; set; } = ".";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class Actor : ICurrentUser
    {
        public Guid GetUserId() => ActorId;
        public string GetTenant() => Home;
        public string Name => "Operator";
        public bool IsAuthenticated() => true;
        public string? GetUserEmail() => null;
        public IEnumerable<Claim>? GetUserClaims() => null;
        public bool IsInRole(string role) => false;
    }

    private sealed class Permissions : IUserPermissionService
    {
        public List<(string Actor, string Permission, CancellationToken Token)> Calls { get; } = [];
        public bool Allowed { get; set; }
        public Exception? Failure { get; set; }

        public Task<bool> HasPermissionAsync(string userId, string permission, CancellationToken cancellationToken = default)
        {
            Calls.Add((userId, permission, cancellationToken));
            return Failure is null ? Task.FromResult(Allowed) : Task.FromException<bool>(Failure);
        }

        public Task<List<string>?> GetPermissionsAsync(string userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task InvalidatePermissionCacheAsync(string userId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
