using System.Data;
using System.Data.Common;
using System.Globalization;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1.Roles;
using global::Identity.Tests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace GhaylStack.Identity.Tests.Acceptance;

public sealed class RoleSelectionContractTests : IAsyncLifetime
{
    private const string Local = "acme";
    private const string Other = "contoso";
    private readonly IdentityAcceptanceStore _store = new();
    private string[] _ordered = [];

    private sealed record Row(string Id, string? Name, string? Description, string Key)
    {
        public GhaylRole Create() => new(Name ?? "temporary", Description)
        {
            Id = Id,
            Name = Name,
            NormalizedName = Key
        };
    }

    private static readonly Row[] LocalRows =
    [
        new("z-null", null, "Dispatch 100% [west] مراجع", "NORMALIZED-01"),
        new("a-empty", "", "Dispatch 100X west", "NORMALIZED-02-DIRECTOR"),
        new("r-20", "Director", "Director O'Brien", "NORMALIZED-20"),
        new("r-10", "Director", null, "NORMALIZED-10"),
        new("id-only-signal", "East_Desk", @"Lead  staff \suite", "NORMALIZED-03"),
        new("near", "EastXDesk", "Lead staff xsuite", "NORMALIZED-04")
    ];

    private static readonly Row Visitor = new("visitor", "Director", "مراجع 100% East_Desk", "NORMALIZED-99");

    public async ValueTask InitializeAsync()
    {
        await _store.InitializeAsync().ConfigureAwait(true);
        var token = TestContext.Current.CancellationToken;
        using var local = _store.Open(Local);
        using var other = _store.Open(Other);
        local.Roles.AddRange(LocalRows.Select(row => row.Create()));
        await local.SaveChangesAsync(token).ConfigureAwait(true);
        other.Roles.Add(Visitor.Create());
        await other.SaveChangesAsync(token).ConfigureAwait(true);

        // Obtain the independent ordering from the provider before any DTO coalescing.
        _ordered = await local.Roles.AsNoTracking().OrderBy(r => r.Name).ThenBy(r => r.Id)
            .Select(r => r.Id).ToArrayAsync(token).ConfigureAwait(true);
        _ordered.ShouldBe(["z-null", "a-empty", "r-10", "r-20", "near", "id-only-signal"]);
    }

    public ValueTask DisposeAsync() => _store.DisposeAsync();

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\u2003\r\n ")]
    public async Task Defaults_and_blank_terms_return_the_manager_tenants_six_rows(string? search)
    {
        using var read = new Read(_store);
        var service = read.Service;
        var page = search is null
            ? await service.GetRolesAsync(cancellationToken: read.Token)
            : await service.GetRolesAsync(search: search, cancellationToken: read.Token);

        AssertPage(page, 1, 20, 6, 1, _ordered);
        read.AssertCommands(2, 20, 0);
    }

    [Theory]
    [InlineData("\u2003diReCTo\t", "r-10,r-20")]
    [InlineData(" dIsPaTchX ", "")]
    [InlineData(" dIsPaTch ", "z-null,a-empty")]
    [InlineData("مراجع", "z-null")]
    [InlineData("%", "z-null")]
    [InlineData("100%", "z-null")]
    [InlineData("_", "id-only-signal")]
    [InlineData("east_d", "id-only-signal")]
    [InlineData("[WeSt]", "z-null")]
    [InlineData(@"\SuItE", "id-only-signal")]
    [InlineData("o'BRieN", "r-20")]
    [InlineData("lead  sta", "id-only-signal")]
    [InlineData("lead sta", "near")]
    [InlineData("NORMALIZED", "")]
    [InlineData("id-only-signal", "")]
    public async Task Search_matches_only_literal_visible_substrings_once_per_role(string search, string expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        var matches = expected.Split(',', StringSplitOptions.RemoveEmptyEntries);
        using var read = new Read(_store);
        var page = await read.Service.GetRolesAsync(search: search, cancellationToken: read.Token);

        AssertPage(page, 1, 20, matches.Length, matches.Length == 0 ? 0 : 1, matches);
        read.AssertCommands(matches.Length == 0 ? 1 : 2, 20, 0, filtered: true);
    }

    [Fact]
    public async Task Switching_the_manager_tenant_selects_only_the_other_tenants_match()
    {
        using var read = new Read(_store, Other);
        var page = await read.Service.GetRolesAsync(search: "director", cancellationToken: read.Token);

        AssertPage(page, 1, 20, 1, 1, [Visitor.Id]);
        read.AssertCommands(2, 20, 0, filtered: true);
    }

    [Fact]
    public async Task Manager_filters_survive_search_and_both_provider_reads()
    {
        using var read = new Read(_store);
        var subset = read.Source.Roles.Where(role => role.Id != "r-10");
        read.Source.Roles.Returns(subset);
        var page = await read.Service.GetRolesAsync(search: "director", cancellationToken: read.Token);

        AssertPage(page, 1, 20, 1, 1, ["r-20"]);
        read.AssertCommands(2, 20, 0, filtered: true);
    }

    [Theory]
    [InlineData(0, 0, 1, 1, 6, 0, 1)]
    [InlineData(int.MinValue, int.MinValue, 1, 1, 6, 0, 1)]
    [InlineData(-1, 2, 1, 2, 3, 0, 2)]
    [InlineData(2, -8, 2, 1, 6, 1, 1)]
    [InlineData(2, 2, 2, 2, 3, 2, 2)]
    [InlineData(3, 2, 3, 2, 3, 4, 2)]
    [InlineData(2, 4, 2, 4, 2, 4, 2)]
    [InlineData(4, 2, 4, 2, 3, 6, 0)]
    [InlineData(1, 200, 1, 200, 1, 0, 6)]
    [InlineData(1, 201, 1, 200, 1, 0, 6)]
    [InlineData(1, int.MaxValue, 1, 200, 1, 0, 6)]
    [InlineData(int.MaxValue, int.MaxValue, int.MaxValue, 200, 1, 429_496_729_200L, 0)]
    [InlineData(1_073_741_825, 2, 1_073_741_825, 2, 3, 2_147_483_648L, 0)]
    [InlineData(1_073_741_825, 4, 1_073_741_825, 4, 2, 4_294_967_296L, 0)]
    public async Task Paging_preserves_requested_position_and_skips_unreachable_reads(
        int number, int size, int effectiveNumber, int effectiveSize, int pages, long offset, int length)
    {
        using var read = new Read(_store);
        var page = await read.Service.GetRolesAsync(number, size, cancellationToken: read.Token);

        string[] ids = length == 0 ? [] : _ordered[(int)offset..((int)offset + length)];
        AssertPage(page, effectiveNumber, effectiveSize, 6, pages, ids);
        read.AssertCommands(length == 0 ? 1 : 2, effectiveSize, offset);
    }

    [Theory]
    [InlineData("director", 2, 1)]
    [InlineData("no match", 0, 0)]
    public async Task Empty_filtered_pages_keep_the_filtered_count_and_previous_flag(string term, long total, int pages)
    {
        using var read = new Read(_store);
        var page = await read.Service.GetRolesAsync(2, 2, term, read.Token);

        AssertPage(page, 2, 2, total, pages, []);
        read.AssertCommands(1, 2, 2, filtered: true);
    }

    [Theory]
    [InlineData(1, 1, 2_147_483_648L, int.MaxValue, 0, 1)]
    [InlineData(1, 200, long.MaxValue, int.MaxValue, 0, 6)]
    [InlineData(1, 200, 4_294_967_401L, 21_474_838, 0, 6)]
    [InlineData(1_073_741_825, 2, 2_147_483_649L, 1_073_741_825, 2_147_483_648L, 0)]
    [InlineData(1_073_741_825, 4, 4_294_967_300L, 1_073_741_825, 4_294_967_296L, 0)]
    public async Task Wide_totals_preserve_the_exact_count_and_cumulative_provider_offset(
        int number, int size, long total, int pages, long offset, int length)
    {
        using var read = new Read(_store);
        read.Probe.SyntheticCount = total;
        var page = await read.Service.GetRolesAsync(number, size, cancellationToken: read.Token);

        AssertPage(page, number, size, total, pages, _ordered[..length]);
        read.AssertCommands(2, size, offset);
    }

    [Fact]
    public async Task Npgsql_translates_filtered_count_and_wide_page_with_no_open_connection()
    {
        using var read = new Read(_store, offlinePostgres: true);
        read.Probe.SyntheticCount = 4_294_967_300L;
        var translated = new InvalidOperationException("Stop at the translated page.");
        read.Probe.OnAttempt = (number, _) =>
        {
            if (number == 2)
                throw translated;
        };

        var pending = read.Service.GetRolesAsync(1_073_741_825, 4, " DiReCToR ", read.Token);
        var observed = await Assert.ThrowsAsync<InvalidOperationException>(() => pending);
        observed.ShouldBeSameAs(translated);
        read.AssertCommands(2, 4, 4_294_967_296L, filtered: true);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\u2003 ")]
    public async Task Blank_actor_tenant_retains_the_resolved_store_filter(string? actor)
    {
        using var read = new Read(_store);
        read.Actor.GetTenant().Returns(actor);
        var page = await read.Service.GetRolesAsync(cancellationToken: read.Token);

        AssertPage(page, 1, 20, 6, 1, _ordered);
        read.AssertCommands(2, 20, 0);
    }

    [Theory]
    [InlineData("missing manager", "Identity.RoleManagerNotResolved")]
    [InlineData("plain store", "Identity.RoleStoreNotConfigured")]
    [InlineData("unsupported getter", "Identity.RoleStoreNotConfigured")]
    [InlineData("null query", "Identity.RoleStoreNotConfigured")]
    [InlineData("absent context", "Identity.RoleNotFound")]
    [InlineData("absent record", "Identity.RoleNotFound")]
    [InlineData("null id", "Identity.RoleNotFound")]
    [InlineData("empty id", "Identity.RoleNotFound")]
    [InlineData("blank id", "Identity.RoleNotFound")]
    [InlineData("other actor", "Identity.RoleNotFound")]
    [InlineData("case mismatch", "Identity.RoleNotFound")]
    [InlineData("padded actor", "Identity.RoleNotFound")]
    public async Task Guard_failures_fault_the_returned_task_before_cancellation_or_provider_access(
        string failure, string key)
    {
        using var read = new Read(_store);
        using var plain = NewManager(Substitute.For<IRoleStore<GhaylRole>>());
        var manager = failure switch
        {
            "missing manager" => null,
            "plain store" => plain,
            _ => read.Manager
        };
        if (failure == "unsupported getter")
            read.Source.Roles.Returns(_ => throw new NotSupportedException());
        if (failure == "null query")
            read.Source.Roles.Returns((IQueryable<GhaylRole>)null!);

        var unresolved = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        unresolved.MultiTenantContext.Returns((IMultiTenantContext<AppTenantInfo>)null!);
        ((IMultiTenantContextAccessor)unresolved).MultiTenantContext.Returns((IMultiTenantContext)null!);
        var accessor = failure switch
        {
            "other actor" or "case mismatch" or "padded actor" => Tenant(Local),
            "blank id" => Tenant(" \t "),
            "empty id" => Tenant(""),
            "null id" => Tenant(null),
            "absent record" => Tenant(null, missingRecord: true),
            _ => unresolved
        };
        read.Actor.GetTenant().Returns(failure switch
        {
            "other actor" => Other,
            "case mismatch" => "ACME",
            "padded actor" => " acme ",
            _ => ""
        });
        var service = new RoleService(manager!, read.Argument, accessor, read.Actor, read.Permissions);
        foreach (var cancelled in new[] { false, true })
        {
            if (cancelled)
                await read.Cancellation.CancelAsync();
            var pending = service.GetRolesAsync(cancellationToken: read.Token);
            var error = await Assert.ThrowsAsync<NotFoundException>(() => pending);
            error.MessageKey.ShouldBe(key);
            read.AssertCommands(0, 20, 0);
        }
    }

    [Fact]
    public async Task Unrelated_manager_source_errors_keep_their_identity()
    {
        using var read = new Read(_store);
        var failure = new InvalidOperationException("role source");
        read.Source.Roles.Returns(_ => throw failure);
        var pending = read.Service.GetRolesAsync(cancellationToken: read.Token);
        var observed = await Assert.ThrowsAsync<InvalidOperationException>(() => pending);
        observed.ShouldBeSameAs(failure);
        read.AssertCommands(0, 20, 0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Provider_errors_are_never_reclassified_or_retried(int attempt)
    {
        using var read = new Read(_store);
        var failure = new NotSupportedException("query execution");
        read.Probe.OnAttempt = (number, _) =>
        {
            if (number == attempt)
                throw failure;
        };
        var pending = read.Service.GetRolesAsync(search: "director", cancellationToken: read.Token);
        var observed = await Assert.ThrowsAsync<NotSupportedException>(() => pending);

        observed.ShouldBeSameAs(failure);
        read.AssertCommands(attempt, 20, 0, filtered: true);
    }

    [Fact]
    public async Task Precancellation_with_valid_guards_reaches_the_provider_and_returns_no_result()
    {
        using var read = new Read(_store);
        await read.Cancellation.CancelAsync();
        var pending = read.Service.GetRolesAsync(cancellationToken: read.Token);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        error.CancellationToken.ShouldBe(read.Token);
        read.AssertCommands(1, 20, 0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Provider_cancellation_with_the_caller_token_propagates_without_retry(int attempt)
    {
        using var read = new Read(_store);
        read.Probe.OnAttempt = (number, token) =>
        {
            if (number != attempt)
                return;
            read.Cancellation.Cancel();
            token.ThrowIfCancellationRequested();
        };
        var pending = read.Service.GetRolesAsync(cancellationToken: read.Token);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        error.CancellationToken.ShouldBe(read.Token);
        read.AssertCommands(attempt, 20, 0);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Cancellation_at_materialization_does_not_retry_or_return_partial_results(int attempt)
    {
        using var read = new Read(_store);
        read.Probe.OnReader = (number, token) =>
        {
            token.ShouldBe(read.Token);
            if (number == attempt)
                read.Cancellation.Cancel();
        };
        var pending = read.Service.GetRolesAsync(cancellationToken: read.Token);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        // SQLite can supply its own exception token after the reader has opened.
        read.Token.IsCancellationRequested.ShouldBeTrue();
        pending.IsCanceled.ShouldBeTrue();
        read.AssertCommands(attempt, 20, 0);
    }

    private static void AssertPage(PagedResponse<RoleDto> page, int number, int size, long total, int pages, string[] ids)
    {
        page.PageNumber.ShouldBe(number);
        page.PageSize.ShouldBe(size);
        page.TotalCount.ShouldBe(total);
        page.TotalPages.ShouldBe(pages);
        page.HasPrevious.ShouldBe(number > 1);
        page.HasNext.ShouldBe(number < pages);
        var items = page.Items.ShouldBeOfType<RoleDto[]>();
        items.Select(item => item.Id).ShouldBe(ids);
        foreach (var item in items)
        {
            var original = LocalRows.Append(Visitor).Single(row => row.Id == item.Id);
            item.Name.ShouldBe(original.Name ?? "");
            item.Description.ShouldBe(original.Description);
            item.Permissions.ShouldBeNull();
        }
    }

    private static IMultiTenantContextAccessor<AppTenantInfo> Tenant(string? id, bool missingRecord = false)
    {
        var tenant = missingRecord ? null : new AppTenantInfo { Id = id!, Identifier = id!, Name = "Synthetic tenant" };
        var context = Substitute.For<IMultiTenantContext<AppTenantInfo>>();
        context.TenantInfo.Returns(tenant);
        ((IMultiTenantContext)context).TenantInfo.Returns(tenant);
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(context);
        ((IMultiTenantContextAccessor)accessor).MultiTenantContext.Returns(context);
        return accessor;
    }

    private static RoleManager<GhaylRole> NewManager(IRoleStore<GhaylRole> store) =>
        new(store, [], new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(),
            Substitute.For<ILogger<RoleManager<GhaylRole>>>());

    private sealed class Read : IDisposable
    {
        private readonly string _tenant;
        private readonly IdentityDbContext _database;
        public IdentityDbContext Argument { get; }
        public ICurrentUser Actor { get; } = Substitute.For<ICurrentUser>();
        public IUserPermissionService Permissions { get; } = Substitute.For<IUserPermissionService>();
        public IQueryableRoleStore<GhaylRole> Source { get; } = Substitute.For<IQueryableRoleStore<GhaylRole>>();
        public RoleManager<GhaylRole> Manager { get; }
        public RoleService Service { get; }
        public CommandProbe Probe { get; } = new();
        public CancellationTokenSource Cancellation { get; } =
            CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        public CancellationToken Token => Cancellation.Token;

        public Read(IdentityAcceptanceStore store, string tenant = Local, bool offlinePostgres = false)
        {
            _tenant = tenant;
            // The constructor context deliberately points at a different tenant.
            Argument = store.Open(tenant == Local ? Other : Local);
            var builder = new DbContextOptionsBuilder<IdentityDbContext>().AddInterceptors(Probe);
            if (offlinePostgres)
                builder.UseNpgsql("Host=offline.invalid;Pooling=false").AddInterceptors(new OfflineConnection());
            else
                builder.UseSqlite(Argument.Database.GetDbConnection());
            var accessor = Tenant(tenant);
            var environment = Substitute.For<IHostEnvironment>();
            environment.EnvironmentName.Returns(Environments.Development);
            _database = new IdentityDbContext(accessor, builder.Options, Options.Create(new DatabaseOptions()), environment);
            Source.Roles.Returns(_database.Roles);
            Manager = NewManager(Source);
            Actor.GetTenant().Returns(tenant);
            Service = new RoleService(Manager, Argument, accessor, Actor, Permissions);
        }

        public void AssertCommands(int count, int size, long offset, bool filtered = false)
        {
            Argument.ChangeTracker.Entries().ShouldBeEmpty();
            _database.ChangeTracker.Entries().ShouldBeEmpty();
            Permissions.ReceivedCalls().ShouldBeEmpty();
            Probe.Commands.Count.ShouldBe(count);
            foreach (var command in Probe.Commands)
                command.AssertScope(_tenant, filtered, Token);
            if (count > 0)
                Probe.Commands[0].AssertCount();
            if (count > 1)
                Probe.Commands[1].AssertWindow(size, offset);
        }

        public void Dispose()
        {
            Manager.Dispose();
            Cancellation.Dispose();
            _database.Dispose();
            Probe.Dispose();
            Argument.Dispose();
        }
    }

    private sealed class OfflineConnection : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result) =>
            throw new InvalidOperationException("Synchronous PostgreSQL access is disabled.");

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            connection.State.ShouldBe(ConnectionState.Closed);
            return ValueTask.FromResult(InterceptionResult.Suppress());
        }
    }

    private sealed class CommandProbe : DbCommandInterceptor, IDisposable
    {
        private readonly DataTable _table = new() { Locale = CultureInfo.InvariantCulture };
        public void Dispose() => _table.Dispose();
        public List<Statement> Commands { get; } = [];
        public long? SyntheticCount { get; set; }
        public Action<int, CancellationToken>? OnAttempt { get; set; }
        public Action<int, CancellationToken>? OnReader { get; set; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result) =>
            throw new InvalidOperationException("Role selection must use asynchronous reads.");

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(new Statement(command, cancellationToken));
            OnAttempt?.Invoke(Commands.Count, cancellationToken);
            if (Commands.Count == 1 && SyntheticCount is long count)
            {
                _table.Columns.Add("Count", typeof(long));
                _table.Rows.Add(count);
                result = InterceptionResult<DbDataReader>.SuppressWithResult(_table.CreateDataReader());
            }
            return ValueTask.FromResult(result);
        }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command,
            CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            OnReader?.Invoke(Commands.Count, cancellationToken);
            return ValueTask.FromResult(result);
        }
    }

    private sealed class Statement(DbCommand command, CancellationToken token)
    {
        private readonly Dictionary<string, object?> _arguments = command.Parameters.Cast<DbParameter>()
            .ToDictionary(p => p.ParameterName.TrimStart('@'), p => p.Value, StringComparer.OrdinalIgnoreCase);
        private readonly string[] _words = command.CommandText.ToUpperInvariant()
            .Replace("\"", "", StringComparison.Ordinal)
            .Split([' ', '\r', '\n', '\t', ',', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word[(word.LastIndexOf('.', StringComparison.Ordinal) + 1)..]).ToArray();

        public void AssertScope(string tenant, bool filtered, CancellationToken expected)
        {
            token.ShouldBe(expected);
            _words.ShouldContain("WHERE");
            _words.ShouldContain("TENANTID");
            _arguments.Values.ShouldContain(tenant);
            _words.ShouldNotContain("NORMALIZEDNAME");
            _words.ShouldNotContain("JOIN");
            if (filtered)
            {
                var targets = _words.Index().Where(pair => pair.Item == "UPPER")
                    .Select(pair => _words[pair.Index + 1]).ToArray();
                targets.ShouldContain("NAME");
                targets.ShouldContain("DESCRIPTION");
            }
            else
                _words.ShouldNotContain("UPPER");
        }

        public void AssertCount()
        {
            _words.ShouldContain("COUNT");
            _words.ShouldNotContain("ORDER");
            _words.ShouldNotContain("LIMIT");
            _words.ShouldNotContain("OFFSET");
        }

        public void AssertWindow(int size, long offset)
        {
            _words.ShouldNotContain("COUNT");
            var start = Array.IndexOf(_words, "ORDER");
            start.ShouldBeGreaterThan(0);
            _words[(start + 1)..(start + 4)].ShouldBe(["BY", "NAME", "ID"]);
            _words.ShouldNotContain("DESC");
            ValuesAfter("LIMIT").ShouldContain((long)size);
            ValuesAfter("OFFSET").Sum().ShouldBe(offset);
        }

        private IEnumerable<long> ValuesAfter(string keyword)
        {
            for (var index = 0; index < _words.Length - 1; index++)
            {
                if (_words[index] != keyword)
                    continue;
                var value = _words[index + 1];
                yield return value.StartsWith('@', StringComparison.Ordinal)
                    ? Convert.ToInt64(_arguments[value[1..]], CultureInfo.InvariantCulture)
                    : long.Parse(value, CultureInfo.InvariantCulture);
            }
        }
    }
}
