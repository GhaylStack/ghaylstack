using System.Data.Common;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenants;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Multitenancy.Features.v1.GetTenants;
using GhaylStack.Modules.Multitenancy.Provisioning;
using GhaylStack.Modules.Multitenancy.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace GhaylStack.Modules.Multitenancy.Tests.Acceptance;

public sealed class TenantSelectionContractTests
{
    private static readonly Type SelectionType = typeof(TenantService).Assembly.GetType(
        "GhaylStack.Modules.Multitenancy.Features.v1.GetTenants.GetTenantsSpecification",
        throwOnError: true)!;
    private const string RepeatedSort = "-name,+Name,-Id";

    private static ISpecification<AppTenantInfo, TenantDto> Selection(GetTenantsQuery query) =>
        (ISpecification<AppTenantInfo, TenantDto>)SelectionType
            .GetConstructor([typeof(GetTenantsQuery)])!.Invoke([query]);

    [Fact]
    public void Null_query_fails_at_the_constructor_boundary()
    {
        var thrown = Should.Throw<TargetInvocationException>(() => Selection(null!));
        thrown.InnerException.ShouldBeOfType<ArgumentNullException>().ParamName.ShouldBe("query");
    }

    [Fact]
    public void Shape_and_default_state_are_stable()
    {
        var query = new GetTenantsQuery();
        typeof(GetTenantsQuery).IsPublic.ShouldBeTrue();
        typeof(GetTenantsQuery).IsSealed.ShouldBeTrue();
        typeof(TenantDto).IsPublic.ShouldBeTrue();
        typeof(TenantDto).IsSealed.ShouldBeTrue();
        typeof(GetTenantsQuery).GetInterfaces().ShouldContain(contract => contract.Name == "IPagedQuery");
        typeof(GetTenantsQuery).GetInterfaces().ShouldContain(contract => contract == typeof(Mediator.IQuery<PagedResponse<TenantDto>>));
        query.PageNumber.ShouldBeNull();
        query.PageSize.ShouldBeNull();
        query.Sort.ShouldBeNull();
        SelectionType.IsNotPublic.ShouldBeTrue();
        SelectionType.IsSealed.ShouldBeTrue();
        SelectionType.BaseType.ShouldBe(typeof(Specification<AppTenantInfo, TenantDto>));
        var parameter = SelectionType.GetConstructors().Single().GetParameters().Single();
        parameter.Name.ShouldBe("query");
        parameter.ParameterType.ShouldBe(typeof(GetTenantsQuery));
        parameter.IsOptional.ShouldBeFalse();

        const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var columns = SelectionType.GetField("SortColumns", hidden | BindingFlags.Static)!;
        columns.IsInitOnly.ShouldBeTrue();
        var map = columns.GetValue(null)
            .ShouldBeOfType<Dictionary<string, Expression<Func<AppTenantInfo, object>>>>();
        map.Comparer.ShouldBe(StringComparer.OrdinalIgnoreCase);
        string.Join(",", map.Keys.Order(StringComparer.Ordinal)).ShouldBe("AdminEmail,ConnectionString,Id,IsActive,Issuer,Name,ValidUpto");
        var fallback = SelectionType.GetMethod("OrderByNameAndId", hidden | BindingFlags.Instance)!;
        fallback.ReturnType.ShouldBe(typeof(void));
        fallback.GetParameters().ShouldBeEmpty();

        var specification = Selection(query);
        specification.AsNoTracking.ShouldBeTrue();
        specification.AsSplitQuery.ShouldBeFalse();
        specification.IgnoreQueryFilters.ShouldBeFalse();
        specification.Criteria.ShouldBeNull();
        specification.Includes.ShouldBeEmpty();
        specification.IncludeStrings.ShouldBeEmpty();
        specification.Selector.ShouldNotBeNull();
        Terms(specification).ShouldBe("Name,Id");
    }

    private static string Terms(ISpecification<AppTenantInfo, TenantDto> specification) =>
        string.Join(",", specification.OrderExpressions.Select(term =>
        {
            var body = term.KeySelector.Body;
            if (body is UnaryExpression { NodeType: ExpressionType.Convert } box)
                body = box.Operand;
            return (term.Descending ? "-" : "") + ((MemberExpression)body).Member.Name;
        }));

    [Theory]
    [InlineData(null, "Name,Id")]
    [InlineData("", "Name,Id")]
    [InlineData(" \t\n", "Name,Id")]
    [InlineData(",, , ", "Name,Id")]
    [InlineData("+", "Name,Id")]
    [InlineData("-", "Name,Id")]
    [InlineData("Identifier,Plan,QuotaLimits", "Name,Id")]
    [InlineData("Name desc,Name.Length,tenant.Id,Name()", "Name,Id")]
    [InlineData("--Name,-+Id,++IsActive,+-Issuer,- -ValidUpto", "Name,Id")]
    [InlineData("  + iD  ", "Id")]
    [InlineData(" - nAmE ", "-Name")]
    [InlineData("junk, - name, , +ID, other", "-Name,Id")]
    [InlineData("unknown,+, ,Bad,\tIssUer ,missing,-", "Issuer")]
    [InlineData("+isactive,-issuer, -AdminEmail", "IsActive,-Issuer,-AdminEmail")]
    [InlineData(RepeatedSort, "-Name,Name,-Id")]
    [InlineData("-ConnectionString", "-ConnectionString")]
    public void Ordering_grammar_retains_only_recognized_terms_in_order(string? sort, string expected)
    {
        Terms(Selection(new GetTenantsQuery { Sort = sort })).ShouldBe(expected);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-2, -3)]
    [InlineData(int.MinValue, int.MaxValue)]
    [InlineData(int.MaxValue, int.MinValue)]
    public void Construction_snapshots_sort_and_leaves_pagination_to_the_caller(int number, int size)
    {
        var sort = new string('x', 201) + ", - AdminEmail";
        var query = new GetTenantsQuery { Sort = sort, PageNumber = number, PageSize = size };
        var first = Selection(query);
        query.Sort.ShouldBe(sort);
        query.PageNumber.ShouldBe(number);
        query.PageSize.ShouldBe(size);
        query.Sort = "Issuer, +IsActive";
        var second = Selection(query);
        query.Sort = null;
        Terms(first).ShouldBe("-AdminEmail");
        Terms(second).ShouldBe("Issuer,IsActive");
        Terms(Selection(query)).ShouldBe("Name,Id");
        first.Criteria.ShouldBeNull();
        first.OrderExpressions.ShouldNotBeSameAs(second.OrderExpressions);
        var rows = CatalogRows();
        string.Join(",", rows.AsQueryable().ApplySpecification(first).Select(row => row.Id))
            .ShouldBe("b,root,a");
    }

    private static AppTenantInfo[] CatalogRows() =>
    [
        Row("b", "alias-a", "Maple", "z", "sample-only-2", null, 2040, true),
        Row("a", "alias-c", "Maple", "a", "sample-only-3", "alpha", 2010, false),
        Row("root", "alias-b", "Aster", "r", "sample-only-1", "zulu", 2030, true)
    ];

    private static AppTenantInfo Row(string id, string alias, string? name, string email,
        string connection, string? issuer, int year, bool active) =>
        new(id, alias, name)
        {
            AdminEmail = email + "@example.invalid",
            ConnectionString = connection,
            Issuer = issuer,
            ValidUpto = new DateTime(year, 3, 4, 10, 11, 12, DateTimeKind.Utc),
            IsActive = active
        };

    private static void AssertTenant(TenantDto actual, AppTenantInfo source, bool redacted = false)
    {
        actual.Id.ShouldBe(source.Id);
        actual.Name.ShouldBe(source.Name);
        actual.AdminEmail.ShouldBe(source.AdminEmail);
        actual.ConnectionString.ShouldBe(redacted ? null : source.ConnectionString);
        actual.Issuer.ShouldBe(source.Issuer);
        actual.ValidUpto.ShouldBe(source.ValidUpto);
        actual.IsActive.ShouldBe(source.IsActive);
    }

    [Theory]
    [InlineData("sample-only-none", null)]
    [InlineData("", "  Untrimmed  ")]
    [InlineData("sample-only-value", "Synthetic")]
    public void Direct_projection_copies_each_stored_value_including_missing_names(string marker, string? name)
    {
        var row = Row("id", "different-alias", name, " padded ", marker, "  issuer  ", 1999, true);
        var select = Selection(new GetTenantsQuery()).Selector.Compile();
        var first = select(row);
        var second = select(row);
        first.ShouldNotBeSameAs(second);
        AssertTenant(first, row);
        first.ValidUpto.Kind.ShouldBe(DateTimeKind.Utc);
        first.Name.ShouldBe(name);
        first.ConnectionString.ShouldBe(marker);
        first.Id.ShouldBe("id");
        first.Name = "changed";
        first.ConnectionString = "sample-only-changed";
        AssertTenant(second, row);
        row.ConnectionString.ShouldBe(marker);
        typeof(TenantDto).GetProperties().Select(property => property.Name)
            .ShouldNotContain(property => property == "Identifier" || property == "Plan" || property == "QuotaLimits");
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class Reads : DbCommandInterceptor
    {
        public List<string> Statements { get; } = [];
        public List<CancellationToken> Tokens { get; } = [];
        public Exception? Failure { get; init; }
        public int FailAt { get; init; } = 1;
        public long? OverrideCount { get; init; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Capture(command, cancellationToken);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Capture(command, default);
            return result;
        }

        private void Capture(DbCommand command, CancellationToken token)
        {
            string sql = command.CommandText;
            if (!sql.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)) return;
            Statements.Add(sql);
            Tokens.Add(token);
            if (Failure != null && Statements.Count == FailAt) throw Failure;
            if (OverrideCount is long count && sql.Contains("COUNT(", StringComparison.OrdinalIgnoreCase))
            {
                var value = command.CreateParameter();
                value.ParameterName = "@count";
                value.Value = count;
                command.Parameters.Add(value);
                command.CommandText = "SELECT @count";
            }
        }
    }

    private static async Task<TenantDbContext> OpenAsync(Reads reads, params AppTenantInfo[] rows)
    {
        var options = new DbContextOptionsBuilder<TenantDbContext>()
            .UseSqlite("Data Source=:memory:")
            .AddInterceptors(reads).Options;
        var db = new TenantDbContext(options);
        try
        {
            await db.Database.OpenConnectionAsync(Token).ConfigureAwait(false);
            await db.Database.EnsureCreatedAsync(Token).ConfigureAwait(false);
            // Flush each row so EF cannot sort inserts by primary key before SQLite sees them.
            foreach (var row in rows)
            {
                db.Add(row);
                await db.SaveChangesAsync(Token).ConfigureAwait(false);
            }
            db.ChangeTracker.Clear();
            reads.Statements.Clear();
            reads.Tokens.Clear();
            return db;
        }
        catch
        {
            await db.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static TenantService Service(TenantDbContext db) =>
        new(Substitute.For<IMultiTenantStore<AppTenantInfo>>(),
            Options.Create(new DatabaseOptions()), Substitute.For<IServiceProvider>(), db,
            Substitute.For<ITenantProvisioningService>(), TimeProvider.System,
            Options.Create(new TenantBillingOptions()), NullLogger<TenantService>.Instance);

    private static string SelectedColumns(string command) =>
        command[..command.IndexOf("FROM ", StringComparison.OrdinalIgnoreCase)];

    private static string SqlOrder(string command)
    {
        var order = command.Split("ORDER BY ", StringSplitOptions.None)[1]
            .Split("LIMIT ", StringSplitOptions.None)[0].Trim().TrimEnd(';');
        return string.Join(",", order.Split(',', StringSplitOptions.TrimEntries).Select(term =>
        {
            var parts = term.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return (parts.Contains("DESC") ? "-" : "") + parts[0].Split('.')[^1].Trim('"');
        }));
    }

    private static void AssertSqlOrder(string command, string? sort, string effective)
    {
        var actual = SqlOrder(command);
        // Providers may keep repeated terms or drop later copies of a key.
        if (sort == RepeatedSort && actual == "-Name,Name,-Id") return;
        actual.ShouldBe(effective);
    }

    [Theory]
    [InlineData(" + iD ", "Id", "a,b,root")]
    [InlineData(" - iD ", "-Id", "root,b,a")]
    [InlineData(" + nAmE ", "Name", "root,a,b", "root,b,a")]
    [InlineData(" - nAmE ", "-Name", "a,b,root", "b,a,root")]
    [InlineData(" + AdMinEmaiL ", "AdminEmail", "a,root,b")]
    [InlineData(" - AdMinEmaiL ", "-AdminEmail", "b,root,a")]
    [InlineData(" + ConnEctionSTring ", "ConnectionString", "root,b,a")]
    [InlineData(" - ConnEctionSTring ", "-ConnectionString", "a,b,root")]
    [InlineData(" + IsSuEr ", "Issuer", "b,a,root")]
    [InlineData(" - IsSuEr ", "-Issuer", "root,a,b")]
    [InlineData(" + vAlidUpTo ", "ValidUpto", "a,root,b")]
    [InlineData(" - vAlidUpTo ", "-ValidUpto", "b,root,a")]
    [InlineData(" + iSActIve ", "IsActive", "a,b,root", "a,root,b")]
    [InlineData(" - iSActIve ", "-IsActive", "b,root,a", "root,b,a")]
    [InlineData(RepeatedSort, "-Name,-Id", "b,a,root")]
    [InlineData("+isactive,-issuer,-AdminEmail", "IsActive,-Issuer,-AdminEmail", "a,root,b")]
    [InlineData(null, "Name,Id", "root,a,b")]
    public async Task Sqlite_orders_on_stored_columns_and_public_pages_never_select_connection_data(
        string? sort, string order, string ids, string? tiedIds = null)
    {
        var rows = CatalogRows();
        var reads = new Reads();
        using var db = await OpenAsync(reads, rows);
        var query = new GetTenantsQuery { Sort = sort };
        var selection = Selection(query);
        Terms(selection).ShouldBe(sort == RepeatedSort ? "-Name,Name,-Id" : order);
        var internalRows = await db.Set<AppTenantInfo>().ApplySpecification(selection).ToListAsync(Token);
        SelectedColumns(reads.Statements.Single()).ShouldContain("ConnectionString");
        AssertSqlOrder(reads.Statements.Single(), sort, order);
        foreach (var row in internalRows) AssertTenant(row, rows.Single(r => r.Id == row.Id));
        new[] { ids, tiedIds }.ShouldContain(string.Join(",", internalRows.Select(row => row.Id)));

        var page = await Service(db).GetAllAsync(query, Token);
        reads.Statements.Count.ShouldBe(3);
        reads.Statements[1].ShouldContain("COUNT(");
        SelectedColumns(reads.Statements[2]).ShouldNotContain("ConnectionString");
        AssertSqlOrder(reads.Statements[2], sort, order);
        new[] { ids, tiedIds }.ShouldContain(string.Join(",", page.Items.Select(row => row.Id)));
        foreach (var row in page.Items) AssertTenant(row, rows.Single(r => r.Id == row.Id), redacted: true);
        JsonSerializer.Serialize(page).ShouldNotContain("sample-only-");
        db.ChangeTracker.Entries().ShouldBeEmpty();
        var retained = await db.Set<AppTenantInfo>().AsNoTracking().ToListAsync(Token);
        foreach (var original in rows)
            retained.Single(row => row.Id == original.Id).ConnectionString.ShouldBe(original.ConnectionString);
    }

    [Fact]
    public async Task Relational_projection_supports_composition_and_a_missing_name_without_substitution()
    {
        var reads = new Reads();
        var unnamed = Row("none", "alias-x", null, "n", "", null, 2009, false);
        using var db = await OpenAsync(reads, [.. CatalogRows(), unnamed]);
        var projected = db.Set<AppTenantInfo>().Where(row => row.Id != "root")
            .ApplySpecification(Selection(new GetTenantsQuery { PageNumber = 5, PageSize = 1 }));
        var further = projected.Where(row => !row.IsActive)
            .OrderByDescending(row => row.Id).Select(row => new { row.Id, row.Name })
            .Skip(1).Take(1);
        reads.Statements.ShouldBeEmpty();
        var result = await further.ToListAsync(Token);
        result.Single().Id.ShouldBe("a");
        var sql = reads.Statements.Single();
        sql.ShouldContain("WHERE");
        sql.ShouldContain("LIMIT");
        sql.ShouldContain("OFFSET");
        SqlOrder(sql).ShouldBe("-Id");
        SelectedColumns(sql).ShouldNotContain("ConnectionString");
        var all = await projected.ToListAsync(Token);
        string.Join(",", all.Select(row => row.Id)).ShouldBe("none,a,b");
        all[0].Name.ShouldBeNull();
        all[0].ConnectionString.ShouldBe("");
        var page = await Service(db).GetAllAsync(new GetTenantsQuery(), Token);
        page.Items.Single(row => row.Id == "none").Name.ShouldBeNull();
        db.ChangeTracker.Entries().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(1, 2, 1, 2, 2, "root,a")]
    [InlineData(2, 2, 2, 2, 2, "b")]
    [InlineData(90, 2, 2, 2, 2, "b")]
    [InlineData(null, null, 1, 20, 1, "root,a,b")]
    [InlineData(0, 0, 1, 20, 1, "root,a,b")]
    [InlineData(-9, -5, 1, 20, 1, "root,a,b")]
    [InlineData(int.MaxValue, int.MaxValue, 1, 100, 1, "root,a,b")]
    public async Task Service_counts_then_pages_in_stable_catalog_order(
        int? page, int? size, int expectedPage, int expectedSize, int totalPages, string ids)
    {
        var reads = new Reads();
        using var db = await OpenAsync(reads, CatalogRows());
        var request = new GetTenantsQuery { PageNumber = page, PageSize = size };
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var result = await Service(db).GetAllAsync(request, source.Token);
        result.PageNumber.ShouldBe(expectedPage);
        result.PageSize.ShouldBe(expectedSize);
        result.TotalCount.ShouldBe(3L);
        result.TotalPages.ShouldBe(totalPages);
        string.Join(",", result.Items.Select(row => row.Id)).ShouldBe(ids);
        reads.Statements.Count.ShouldBe(2);
        reads.Statements[0].ShouldContain("COUNT(");
        var pageRead = reads.Statements[1];
        pageRead.ShouldContain("LIMIT ");
        if (expectedPage > 1) pageRead.ShouldContain("OFFSET ");
        SqlOrder(pageRead).ShouldBe("Name,Id");
        SelectedColumns(pageRead).ShouldNotContain("ConnectionString");
        reads.Tokens.ShouldAllBe(token => token == source.Token);
        db.ChangeTracker.Entries().ShouldBeEmpty();
    }

    [Fact]
    public async Task Empty_catalog_has_no_page_read()
    {
        var reads = new Reads();
        using var db = await OpenAsync(reads);
        var page = await Service(db).GetAllAsync(new GetTenantsQuery { PageNumber = 2 }, Token);
        page.Items.ShouldBeEmpty();
        page.TotalCount.ShouldBe(0L);
        page.TotalPages.ShouldBe(0);
        page.PageNumber.ShouldBe(1);
        page.PageSize.ShouldBe(20);
        reads.Statements.Single().ShouldContain("COUNT(");
    }

    [Theory]
    [InlineData(2147483649L, 2, 1073741825)]
    [InlineData(8589934601L, 3, int.MaxValue)]
    public async Task Count_exceeding_Int32_preserves_totals_and_skips_unrepresentable_offsets(
        long count, int size, int expectedPage)
    {
        var reads = new Reads { OverrideCount = count };
        using var db = await OpenAsync(reads);
        var page = await Service(db).GetAllAsync(
            new GetTenantsQuery { PageSize = size, PageNumber = int.MaxValue }, Token);
        page.Items.ShouldBeEmpty();
        page.TotalCount.ShouldBe(count);
        page.TotalPages.ShouldBe(expectedPage);
        page.PageNumber.ShouldBe(expectedPage);
        reads.Statements.Single().ShouldContain("COUNT(");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Service_propagates_the_same_failure_on_either_read(int position)
    {
        var failure = new InvalidOperationException("Synthetic provider failure");
        var reads = new Reads { Failure = failure, FailAt = position };
        using var db = await OpenAsync(reads, CatalogRows());
        var service = Service(db);
        var caught = await Should.ThrowAsync<InvalidOperationException>(
            () => service.GetAllAsync(new GetTenantsQuery(), Token));
        caught.ShouldBeSameAs(failure);
        reads.Statements.Count.ShouldBe(position);
    }

    [Fact]
    public async Task Null_and_precancelled_requests_stop_before_reads()
    {
        var reads = new Reads();
        using var db = await OpenAsync(reads, CatalogRows());
        var service = Service(db);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await source.CancelAsync();
        var invalid = await Should.ThrowAsync<ArgumentNullException>(() => service.GetAllAsync(null!, source.Token));
        invalid.ParamName.ShouldBe("query");
        var stopped = await Should.ThrowAsync<OperationCanceledException>(
            () => service.GetAllAsync(new GetTenantsQuery(), source.Token));
        stopped.CancellationToken.ShouldBe(source.Token);
        reads.Statements.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("  ", true)]
    [InlineData("sample-only-handler", true)]
    public async Task Handler_only_clones_pages_with_nonempty_connection_values(string? marker, bool clone)
    {
        using var db = await OpenAsync(new Reads(), CatalogRows());
        var query = new GetTenantsQuery { PageNumber = 1, PageSize = 2, Sort = "-AdminEmail" };
        var original = await Service(db).GetAllAsync(query, Token);
        var originals = original.Items.ToArray();
        originals[0].ConnectionString = "";
        originals[1].ConnectionString = marker;
        var before = JsonSerializer.Serialize(original);
        var service = Substitute.For<ITenantService>();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        service.GetAllAsync(query, source.Token).Returns(original);
        var handler = new GetTenantsQueryHandler(service);
        var result = await handler.Handle(query, source.Token);
        await service.Received(1).GetAllAsync(Arg.Is<GetTenantsQuery>(q => ReferenceEquals(q, query)), source.Token);
        query.Sort.ShouldBe("-AdminEmail");
        query.PageNumber.ShouldBe(1);
        query.PageSize.ShouldBe(2);
        service.ReceivedCalls().Count().ShouldBe(1);
        JsonSerializer.Serialize(original).ShouldBe(before);
        result.PageNumber.ShouldBe(original.PageNumber);
        result.PageSize.ShouldBe(original.PageSize);
        result.TotalCount.ShouldBe(original.TotalCount);
        result.TotalPages.ShouldBe(original.TotalPages);
        result.Items.Count.ShouldBe(original.Items.Count);
        if (!clone)
        {
            result.ShouldBeSameAs(original);
            return;
        }
        result.ShouldNotBeSameAs(original);
        var records = CatalogRows();
        foreach (var (actual, previous) in result.Items.Zip(originals))
        {
            actual.ShouldNotBeSameAs(previous);
            AssertTenant(actual, records.Single(row => row.Id == previous.Id), redacted: true);
        }
        JsonSerializer.Serialize(result).ShouldNotContain("sample-only-");
    }

    [Fact]
    public async Task Handler_checks_null_before_cancellation_and_propagates_service_cancellation()
    {
        var service = Substitute.For<ITenantService>();
        var handler = new GetTenantsQueryHandler(service);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await source.CancelAsync();
        await Should.ThrowAsync<ArgumentNullException>(async () =>
            await handler.Handle(null!, source.Token).ConfigureAwait(false));
        await Should.ThrowAsync<OperationCanceledException>(
            async () => await handler.Handle(new GetTenantsQuery(), source.Token).ConfigureAwait(false));
        service.ReceivedCalls().ShouldBeEmpty();

        using var active = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var query = new GetTenantsQuery();
        var pending = new TaskCompletionSource<PagedResponse<TenantDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.GetAllAsync(query, active.Token).Returns(pending.Task);
        var handling = handler.Handle(query, active.Token).AsTask();
        handling.IsCompleted.ShouldBeFalse();
        await active.CancelAsync();
        pending.SetCanceled(active.Token);
        var stopped = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handling);
        stopped.CancellationToken.ShouldBe(active.Token);
        await service.Received(1).GetAllAsync(query, active.Token);
    }

    [Theory]
    [InlineData(null, null, null, true)]
    [InlineData(1, 1, 0, true)]
    [InlineData(1000000, 100, 200, true)]
    [InlineData(0, 1, 1, false)]
    [InlineData(1, 0, 1, false)]
    [InlineData(1000001, 100, 200, false)]
    [InlineData(1000000, 101, 200, false)]
    [InlineData(1000000, 100, 201, false)]
    public async Task Validation_bounds_are_independent_of_selection(int? number, int? size, int? units, bool valid)
    {
        var query = new GetTenantsQuery
        {
            PageNumber = number,
            PageSize = size,
            Sort = units switch
            {
                null => null,
                >= 2 => new string('x', units.Value - 2) + "\U0001F332",
                _ => new string('x', units.Value)
            }
        };
        using var services = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        var validator = ActivatorUtilities.CreateInstance<GetTenantsQueryValidator>(services);
        var validation = await validator.ValidateAsync(query, Token);
        validation.IsValid.ShouldBe(valid);
        Terms(Selection(query)).ShouldBe("Name,Id");
    }

    [Theory]
    [InlineData(null, "Name,Id")]
    [InlineData(" + isActive, -valIdUpto, +issuer ", "IsActive,-ValidUpto,Issuer")]
    [InlineData("-connectionString", "-ConnectionString")]
    [InlineData(RepeatedSort, "-Name,-Id")]
    [InlineData("-ADMINEMAIL,+id", "-AdminEmail,Id")]
    public void PostgreSql_translates_projected_order_and_paging_without_opening_a_connection(
        string? sort, string expected)
    {
        var options = new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql().Options;
        using var db = new TenantDbContext(options);
        var sql = db.Set<AppTenantInfo>()
            .ApplySpecification(Selection(new GetTenantsQuery { Sort = sort }))
            .Select(row => new { row.Id, row.Name, row.AdminEmail, row.IsActive, row.ValidUpto, row.Issuer })
            .Skip(2).Take(2).ToQueryString();
        SelectedColumns(sql).ShouldNotContain("ConnectionString");
        AssertSqlOrder(sql, sort, expected);
        sql.ShouldContain("LIMIT ");
        sql.ShouldContain("OFFSET ");
    }
}
