using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.SearchUsers;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1.Roles;
using GhaylStack.Modules.Identity.Features.v1.Users.SearchUsers;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace GhaylStack.Identity.Tests.Acceptance;

public sealed class DirectoryReadContractTests
{
    private const string Tenant = "oasis";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null, "r0,r1,r2,r3,r4,r5")]
    [InlineData("", "r0,r1,r2,r3,r4,r5")]
    [InlineData(" \t ", "r0,r1,r2,r3,r4,r5")]
    [InlineData(" aNaL ", "r1,r2")]
    [InlineData(" Medal ", "r0")]
    [InlineData("aUdiT", "r2,r5")]
    [InlineData("  % ", "r1")]
    [InlineData("_", "r2")]
    [InlineData("العربية", "r3")]
    [InlineData("index-marker", "")]
    [InlineData("foreign-only", "")]
    public async Task Role_search_uses_literal_visible_fields_and_preserves_the_projection(
        string? search, string ids)
    {
        using var db = await DirectoryDb.OpenAsync();
        var page = await db.Roles.GetRolesAsync(search: search, cancellationToken: Token);

        var roles = Assert.IsType<RoleDto[]>(page.Items);
        Assert.Equal(ids, string.Join(',', roles.Select(x => x.Id)));
        Assert.Equal(roles.LongLength, page.TotalCount);
        Assert.Equal(roles.Length == 0 ? 0 : 1, page.TotalPages);
        Assert.Equal(1, page.PageNumber);
        Assert.Equal(20, page.PageSize);
        Assert.False(page.HasNext);
        Assert.False(page.HasPrevious);
        Assert.All(roles, role => Assert.Null(role.Permissions));
        if (search is null)
        {
            Assert.Equal("", roles[0].Name);
            Assert.Equal("Medallist", roles[0].Description);
            Assert.Equal("Analyst", roles[1].Name);
            Assert.Equal("100% review", roles[1].Description);
            Assert.Null(roles[4].Description);
        }

        Assert.Empty(db.Context.ChangeTracker.Entries());
        Assert.Empty(db.Permissions.ReceivedCalls());
        Assert.Equal(roles.Length == 0 ? 1 : 2, db.Probe.Reads.Count);
        Assert.All(db.Probe.Reads, read =>
        {
            Assert.Equal(Token, read.CallerToken);
            Assert.Contains("TenantId", read.Sql, StringComparison.Ordinal);
            if (!string.IsNullOrWhiteSpace(search))
            {
                Assert.Contains("upper(", read.Sql, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Description", read.Sql, StringComparison.Ordinal);
                Assert.DoesNotContain("NormalizedName", read.Sql, StringComparison.Ordinal);
            }
        });
    }

    [Theory]
    [InlineData(int.MinValue, int.MinValue, 1, 1, 6, "r0")]
    [InlineData(0, 0, 1, 1, 6, "r0")]
    [InlineData(6, 1, 6, 1, 6, "r5")]
    [InlineData(3, 2, 3, 2, 3, "r4,r5")]
    [InlineData(2, 4, 2, 4, 2, "r4,r5")]
    [InlineData(4, 2, 4, 2, 3, "")]
    [InlineData(1, 200, 1, 200, 1, "r0,r1,r2,r3,r4,r5")]
    [InlineData(1, 201, 1, 200, 1, "r0,r1,r2,r3,r4,r5")]
    [InlineData(int.MaxValue, int.MaxValue, int.MaxValue, 200, 1, "")]
    [InlineData(1_073_741_825, 4, 1_073_741_825, 4, 2, "")]
    public async Task Role_page_normalizes_size_but_retains_requests_beyond_the_end(
        int number, int size, int expectedNumber, int expectedSize, int pages, string ids)
    {
        using var db = await DirectoryDb.OpenAsync();
        var page = await db.Roles.GetRolesAsync(number, size, cancellationToken: Token);

        Assert.Equal((expectedNumber, expectedSize, pages, 6L),
            (page.PageNumber, page.PageSize, page.TotalPages, page.TotalCount));
        Assert.Equal(expectedNumber > 1, page.HasPrevious);
        Assert.Equal(expectedNumber < pages, page.HasNext);
        Assert.Equal(ids, string.Join(',', Assert.IsType<RoleDto[]>(page.Items).Select(x => x.Id)));
        Assert.Contains("COUNT(", db.Probe.Reads[0].Sql, StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(ids))
        {
            Assert.Single(db.Probe.Reads);
            return;
        }

        Assert.Equal(2, db.Probe.Reads.Count);
        var query = db.Probe.Reads[1];
        AssertOrder(query, "Name", "Id");
        Assert.Contains("LIMIT", query.Sql, StringComparison.Ordinal);
        if (number > 1)
        {
            Assert.Contains("OFFSET", query.Sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Role_count_is_filtered_before_deciding_whether_to_read_the_page()
    {
        using var db = await DirectoryDb.OpenAsync();
        var page = await db.Roles.GetRolesAsync(2, 2, "analyst", Token);

        Assert.Equal((2, 2, 1, 2L), (page.PageNumber, page.PageSize, page.TotalPages, page.TotalCount));
        Assert.Empty(page.Items);
        Assert.Contains("COUNT(", Assert.Single(db.Probe.Reads).Sql, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, 1, 2_147_483_648L, int.MaxValue)]
    [InlineData(1, 200, long.MaxValue, int.MaxValue)]
    [InlineData(1, 200, 4_294_967_401L, 21_474_838)]
    [InlineData(1_073_741_825, 2, 2_147_483_649L, 1_073_741_825)]
    [InlineData(1_073_741_825, 4, 4_294_967_300L, 1_073_741_825)]
    public async Task Role_count_keeps_64_bit_precision_and_the_entire_in_range_offset(
        int number, int size, long count, int expectedPages)
    {
        using var db = await DirectoryDb.OpenAsync();
        db.Probe.CountOverride = count;
        var page = await db.Roles.GetRolesAsync(number, size, cancellationToken: Token);

        Assert.Equal(count, page.TotalCount);
        Assert.Equal(expectedPages, page.TotalPages);
        Assert.Equal(number, page.PageNumber);
        Assert.Equal(2, db.Probe.Reads.Count);
        if (number == 1)
        {
            Assert.Equal("r0", page.Items.First().Id);
            return;
        }

        // The count is synthetic. SQLite still executes the real page over the small fixture.
        Assert.Empty(page.Items);
        var read = db.Probe.Reads[1];
        long offset = 0;
        foreach (Match match in Regex.Matches(read.Sql, @"OFFSET\s+([@\w]+)"))
        {
            var value = match.Groups[1].Value;
            offset += read.Values.TryGetValue(value, out var parameter)
                ? Convert.ToInt64(parameter, CultureInfo.InvariantCulture)
                : long.Parse(value, CultureInfo.InvariantCulture);
        }

        Assert.Equal(((long)number - 1) * size, offset);
    }

    [Theory]
    [InlineData("missing-manager", "Identity.RoleManagerNotResolved")]
    [InlineData("unsupported-store", "Identity.RoleStoreNotConfigured")]
    [InlineData("null-query", "Identity.RoleStoreNotConfigured")]
    [InlineData("no-tenant", "Identity.RoleNotFound")]
    [InlineData("different-case", "Identity.RoleNotFound")]
    public async Task Role_guards_fault_asynchronously_even_before_cancellation(
        string condition, string messageKey)
    {
        using var db = await DirectoryDb.OpenAsync();
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await cancelled.CancelAsync();

        var store = Substitute.For<IQueryableRoleStore<GhaylRole>>();
        store.Roles.Returns((IQueryable<GhaylRole>)null!);
        using var manager = condition switch
        {
            "missing-manager" => null,
            "unsupported-store" => CreateRoleManager(Substitute.For<IRoleStore<GhaylRole>>()),
            "null-query" => CreateRoleManager(store),
            _ => CreateRoleManager(db.RoleStore)
        };
        var service = db.CreateRoles(manager!, condition == "different-case" ? Tenant : null, "OASIS");
        var pending = service.GetRolesAsync(int.MaxValue, 200, cancellationToken: cancelled.Token);

        var error = await Assert.ThrowsAsync<NotFoundException>(() => pending);
        Assert.Equal(messageKey, error.MessageKey);
        Assert.Empty(db.Probe.Reads);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Missing_actor_tenant_still_honors_the_current_role_store(string? actor)
    {
        using var db = await DirectoryDb.OpenAsync();
        var result = await db.CreateRoles(db.RoleManager, Tenant, actor)
            .GetRolesAsync(search: "Analyst", cancellationToken: Token);
        Assert.Equal(["r1", "r2"], result.Items.Select(x => x.Id));
    }

    [Fact]
    public async Task Null_user_query_precedes_cancellation_and_cancelled_reads_return_no_rows()
    {
        using var db = await DirectoryDb.OpenAsync();
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await cancelled.CancelAsync();
        await Assert.ThrowsAsync<ArgumentNullException>(() => db.Users.Handle(null!, cancelled.Token).AsTask());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => db.Users.Handle(new SearchUsersQuery(), cancelled.Token).AsTask());
        Assert.Empty(db.Probe.Reads);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => db.Roles.GetRolesAsync(cancellationToken: cancelled.Token));
        Assert.Empty(db.Context.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    public async Task Directory_reads_preserve_database_errors_without_fallback(bool users, int at)
    {
        using var db = await DirectoryDb.OpenAsync();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var failure = new DataException("Synthetic read failure");
        db.Probe.BeforeRead = index =>
        {
            if (index == at)
            {
                throw failure;
            }
        };

        var error = await Assert.ThrowsAsync<DataException>(() => db.ReadAsync(users, linked.Token));
        Assert.Same(failure, error);
        Assert.Equal(at, db.Probe.Reads.Count);
        Assert.All(db.Probe.Reads, read => Assert.Equal(linked.Token, read.CallerToken));
        Assert.Empty(db.Context.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancelling_the_page_after_the_count_reaches_the_provider(bool users)
    {
        using var db = await DirectoryDb.OpenAsync();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(Token);
        db.Probe.BeforeRead = index =>
        {
            if (index == 2)
            {
                linked.Cancel();
            }
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.ReadAsync(users, linked.Token));
        Assert.Equal(2, db.Probe.Reads.Count);
        Assert.All(db.Probe.Reads, read => Assert.Equal(linked.Token, read.CallerToken));
        Assert.Empty(db.Context.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(null, "u4,u2,u3,u6,u1,u5", "FirstName,LastName,Id")]
    [InlineData("  , , ", "u4,u2,u3,u6,u1,u5", "FirstName,LastName,Id")]
    [InlineData("-,", "u5,u1,u2,u3,u6,u4", "-FirstName,Id")]
    [InlineData("unknown", "u4,u1,u2,u3,u6,u5", "FirstName,Id")]
    [InlineData("FirstName, -LastName", "u4,u1,u2,u3,u6,u5", "FirstName,-LastName,Id")]
    [InlineData(" -   uSERname ", "u2,u4,u1,u3,u5,u6", "-UserName,Id")]
    [InlineData("EmAiL", "u2,u3,u1,u4,u5,u6", "Email,Id")]
    [InlineData(" iSActive, -EMAIL", "u6,u4,u3,u5,u1,u2", "IsActive,-Email,Id")]
    [InlineData(" -ISACTIVE, - LASTNAME, ,email", "u1,u2,u5,u4,u3,u6", "-IsActive,-LastName,Email,Id")]
    [InlineData("LASTname, - ISactive, -UserName", "u5,u2,u3,u6,u1,u4", "LastName,-IsActive,-UserName,Id")]
    public async Task User_order_is_composed_in_sql_and_ends_with_a_stable_id(
        string? sort, string ids, string keys)
    {
        using var db = await DirectoryDb.OpenAsync();
        var result = await db.Users.Handle(new SearchUsersQuery { Sort = sort }, Token);

        Assert.Equal(ids, string.Join(',', result.Items.Select(x => x.Id)));
        Assert.Equal(6L, result.TotalCount);
        Assert.Equal(2, db.Probe.Reads.Count);
        Assert.Contains("COUNT(", db.Probe.Reads[0].Sql, StringComparison.OrdinalIgnoreCase);
        var page = db.Probe.Reads[1];
        ArgumentNullException.ThrowIfNull(keys);
        AssertOrder(page, keys.Split(','));
        Assert.Contains("LIMIT", page.Sql, StringComparison.Ordinal);
        Assert.All(db.Probe.Reads, read =>
        {
            Assert.Contains("TenantId", read.Sql, StringComparison.Ordinal);
            Assert.Equal(Token, read.CallerToken);
        });
        Assert.Empty(db.Context.ChangeTracker.Entries());
    }

    [Fact]
    public async Task Duplicate_sort_keys_span_adjacent_pages_and_high_numbers_clamp_to_the_last()
    {
        using var db = await DirectoryDb.OpenAsync();
        var query = new SearchUsersQuery { PageSize = 2, PageNumber = 1, Sort = "FirstName,LastName" };
        var first = await db.Users.Handle(query, Token);
        query.PageNumber = 2;
        var second = await db.Users.Handle(query, Token);
        query.PageNumber = 1_000_000;
        var last = await db.Users.Handle(query, Token);

        Assert.Equal(new[] { "u4", "u2" }, first.Items.Select(x => x.Id));
        Assert.Equal(new[] { "u3", "u6" }, second.Items.Select(x => x.Id));
        Assert.Equal(new[] { "u1", "u5" }, last.Items.Select(x => x.Id));
        Assert.Equal((3, 2, 3, 6L), (last.PageNumber, last.PageSize, last.TotalPages, last.TotalCount));
        Assert.True(first.HasNext);
        Assert.True(second.HasPrevious);
        Assert.True(second.HasNext);
        Assert.False(last.HasNext);
        Assert.Contains("OFFSET", db.Probe.Reads[^1].Sql, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  ", "u4,u2,u3,u6,u1,u5")]
    [InlineData(" زيد ", "u5")]
    [InlineData(" SaLeH  ", "u4,u1")]
    [InlineData("ORTH", "u1")]
    [InlineData(" birCH ", "u3")]
    [InlineData("%", "u6")]
    [InlineData("_", "u6")]
    [InlineData("[", "u6")]
    [InlineData("~", "u6")]
    [InlineData(" ~%_[ ", "u6")]
    [InlineData("foreign-only", "")]
    public async Task User_search_matches_each_visible_field_and_escapes_pattern_characters(
        string search, string ids)
    {
        using var db = await DirectoryDb.OpenAsync();
        var page = await db.Users.Handle(new SearchUsersQuery { Search = search }, Token);

        Assert.Equal(ids, string.Join(',', page.Items.Select(x => x.Id)));
        Assert.Equal(page.Items.Count, page.TotalCount);
        Assert.Equal(1, page.PageNumber);
        Assert.Equal(string.IsNullOrEmpty(ids) ? 0 : 1, page.TotalPages);
        if (!string.IsNullOrWhiteSpace(search))
        {
            Assert.All(db.Probe.Reads, read =>
            {
                Assert.Contains(" LIKE ", read.Sql, StringComparison.Ordinal);
                Assert.Contains(" ESCAPE ", read.Sql, StringComparison.Ordinal);
            });
        }
    }

    [Theory]
    [InlineData(null, null, "r1", null, "u2,u3,u5")]
    [InlineData(null, null, "r2", null, "u2,u1")]
    [InlineData(false, null, "r1", null, "u3")]
    [InlineData(true, true, "r1", null, "u5")]
    [InlineData(true, false, "r1", "Amal", "u2")]
    [InlineData(false, true, null, "Amal", "u3,u6")]
    [InlineData(false, false, null, null, "u4")]
    [InlineData(null, null, "foreign", null, "")]
    [InlineData(null, null, "unknown", null, "")]
    public async Task User_filters_intersect_with_direct_membership_in_the_current_tenant(
        bool? active, bool? confirmed, string? role, string? search, string ids)
    {
        using var db = await DirectoryDb.OpenAsync();
        var query = new SearchUsersQuery
        {
            IsActive = active,
            EmailConfirmed = confirmed,
            RoleId = role,
            Search = search,
            PageNumber = int.MaxValue
        };
        var result = await db.Users.Handle(query, Token);

        Assert.Equal(ids, string.Join(',', result.Items.Select(x => x.Id)));
        Assert.Equal(1, result.PageNumber);
        Assert.Equal(string.IsNullOrEmpty(ids) ? 0 : 1, result.TotalPages);
        Assert.Equal(result.Items.Count, result.TotalCount);
        if (role is not null)
        {
            Assert.Contains("RoleId", db.Probe.Reads[0].Sql, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("Amal", "r1")]
    [InlineData("foreign-only", "foreign")]
    public async Task A_missing_tenant_cannot_list_users_from_a_populated_store(string? search, string? role)
    {
        using var db = await DirectoryDb.OpenAsync();
        using var noTenant = db.NewContext(null);
        Assert.Null(noTenant.TenantInfo);
        // Keep the store populated and scoped to a real tenant to isolate the handler's own guard.
        var handler = new SearchUsersQueryHandler(db.UserManager, noTenant, db.Request);
        var query = new SearchUsersQuery { PageNumber = 3, Search = search, RoleId = role };
        var page = await handler.Handle(query, Token);
        Assert.Empty(page.Items);
        Assert.Equal((1, 0, 0L), (page.PageNumber, page.TotalPages, page.TotalCount));
        var read = Assert.Single(db.Probe.Reads);
        Assert.Contains("COUNT(", read.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Token, read.CallerToken);
    }

    [Fact]
    public async Task A_membership_record_from_another_tenant_cannot_enroll_a_local_user()
    {
        using var db = await DirectoryDb.OpenAsync();
        using var other = db.NewContext("dune");
        db.Probe.Enabled = false;
        var link = new IdentityUserRole<string> { UserId = "u1", RoleId = "foreign" };
        other.UserRoles.Add(link);
        await other.SaveChangesAsync(Token);
        Assert.Equal("dune", other.Entry(link).Property<string>("TenantId").CurrentValue);
        db.Probe.Enabled = true;

        var query = new SearchUsersQuery { RoleId = "foreign", Search = "north" };
        var result = await db.Users.Handle(query, Token);
        Assert.Empty(result.Items);
        Assert.Equal(0L, result.TotalCount);
        var read = Assert.Single(db.Probe.Reads);
        Assert.Contains("RoleId", read.Sql, StringComparison.Ordinal);
        Assert.Contains("TenantId", read.Sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_second_tenant_reads_only_its_own_matching_roles_and_direct_members()
    {
        using var db = await DirectoryDb.OpenAsync();
        using var other = db.NewContext("dune");
        db.UserStore.Users.Returns(other.Users);
        db.RoleStore.Roles.Returns(other.Roles);
        var users = new SearchUsersQueryHandler(db.UserManager, other, db.Request);
        var roles = db.CreateRoles(db.RoleManager, "dune", "dune", other);
        var matches = await roles.GetRolesAsync(search: "Analyst", cancellationToken: Token);
        Assert.Equal("foreign", Assert.Single(matches.Items).Id);

        var query = new SearchUsersQuery { Search = "Amal", RoleId = "foreign" };
        var result = await users.Handle(query, Token);
        Assert.Equal("visitor", Assert.Single(result.Items).Id);
        query.RoleId = "r1";
        var hidden = await users.Handle(query, Token);
        Assert.Empty(hidden.Items);
        Assert.Empty(other.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PostgreSql_translation_preserves_tenant_predicates_order_and_paging_offline(bool users)
    {
        using var db = await DirectoryDb.OpenAsync();
        using var postgres = db.TranslationContext();
        db.RoleStore.Roles.Returns(postgres.Roles);
        db.UserStore.Users.Returns(postgres.Users);
        var handler = new SearchUsersQueryHandler(db.UserManager, postgres, db.Request);
        var roles = db.CreateRoles(db.RoleManager, Tenant, Tenant, postgres);
        var failure = new DataException("Stop before executing the translated page");
        db.Probe.CountOverride = 6;
        db.Probe.BeforeRead = index =>
        {
            if (index == 2)
            {
                throw failure;
            }
        };
        var query = new SearchUsersQuery
        {
            PageNumber = 2, PageSize = 2, Sort = "-IsActive,Email", RoleId = "r1", Search = " y%_[~ "
        };
        var error = await Assert.ThrowsAsync<DataException>(() => users
            ? (Task)handler.Handle(query, Token).AsTask()
            : roles.GetRolesAsync(2, 2, "Reviewer", Token));

        Assert.Same(failure, error);
        Assert.Equal(2, db.Probe.Reads.Count);
        Assert.All(db.Probe.Reads, read =>
        {
            Assert.Equal(Token, read.CallerToken);
            Assert.Contains("TenantId", read.Sql, StringComparison.Ordinal);
            if (users)
            {
                Assert.Contains("RoleId", read.Sql, StringComparison.Ordinal);
                Assert.Contains(" ILIKE ", read.Sql, StringComparison.Ordinal);
                Assert.Contains(" ESCAPE ", read.Sql, StringComparison.Ordinal);
                Assert.Contains("%y~%~_~[~~%", read.Values.Values);
            }
            else
            {
                Assert.Contains("upper(", read.Sql, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Description", read.Sql, StringComparison.Ordinal);
            }
        });
        var page = db.Probe.Reads[1];
        Assert.Contains("OFFSET", page.Sql, StringComparison.Ordinal);
        AssertOrder(page, users ? ["-IsActive", "Email", "Id"] : ["Name", "Id"]);
    }

    [Fact]
    public async Task User_projection_keeps_contact_fields_and_omits_profile_and_second_factor_state()
    {
        using var db = await DirectoryDb.OpenAsync();
        var page = await db.Users.Handle(new SearchUsersQuery { Search = "north" }, Token);

        var user = Assert.Single(page.Items);
        Assert.Equal("u1", user.Id);
        Assert.Equal("north", user.UserName);
        Assert.Equal("Amal", user.FirstName);
        Assert.Equal("Saleh", user.LastName);
        Assert.Equal("cedar@example.test", user.Email);
        Assert.Equal("5550100", user.PhoneNumber);
        Assert.True(user.IsActive);
        Assert.True(user.EmailConfirmed);
        Assert.False(user.TwoFactorEnabled);
        Assert.Null(user.ImageUrl);
        Assert.Null(user.Locale);
        Assert.Null(user.ProfileVersion);
    }

    [Theory]
    [InlineData("https://images.example.test/a.png?v=2#photo", null, "https://images.example.test/a.png?v=2#photo")]
    [InlineData("http://images.example.test/photo", null, "http://images.example.test/photo")]
    [InlineData("uploads/p.png?q=3", "https://example.test/app", "https://example.test/uploads/p.png?q=3")]
    [InlineData("/uploads/p.png#v", "https://example.test:8443/site", "https://example.test:8443/uploads/p.png#v")]
    [InlineData("~/photo.png", "https://example.test", "https://example.test/~/photo.png")]
    [InlineData("uploads/p.png", "invalid", "uploads/p.png")]
    [InlineData("uploads/p.png", "ftp://example.test", "uploads/p.png")]
    [InlineData("uploads/p.png", null, "uploads/p.png")]
    [InlineData("uploads/a%2Fb.png", "https://example.test", "https://example.test/uploads/a%2Fb.png")]
    [InlineData("uploads/p.png?q=%5C", null, "uploads/p.png?q=%5C")]
    [InlineData("https://user@example.test/photo", null, null)]
    [InlineData("ftp://example.test/p.png", null, null)]
    [InlineData("file:///images/photo.png", null, null)]
    [InlineData("//example.test/photo.png", "https://example.test", null)]
    [InlineData("%2F%2Fexample.test/photo.png", null, null)]
    [InlineData("uploads/%2E%2E/p.png", null, null)]
    [InlineData("uploads/../p.png", null, null)]
    [InlineData(@"uploads\p.png", null, null)]
    [InlineData("uploads/%5Cp.png", null, null)]
    [InlineData("uploads/%0Ap.png", null, null)]
    [InlineData("?q=photo", null, null)]
    [InlineData("#photo", null, null)]
    [InlineData(" ", null, null)]
    public async Task User_images_validate_the_path_before_resolving_against_the_origin(
        string image, string? origin, string? expected)
    {
        using var db = await DirectoryDb.OpenAsync(new Uri(image, UriKind.RelativeOrAbsolute));
        db.Request.Origin.Returns(origin);
        var page = await db.Users.Handle(new SearchUsersQuery { Search = "north" }, Token);
        Assert.Equal(expected, Assert.Single(page.Items).ImageUrl);
    }

    private static void AssertOrder(Read read, params string[] expected)
    {
        var order = Regex.Match(read.Sql, @"ORDER BY\s+(.+?)\s+LIMIT", RegexOptions.Singleline);
        Assert.True(order.Success, read.Sql);
        var keys = order.Groups[1].Value.Split(',').Select(key =>
        {
            var parts = key.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var name = parts[0].Split('.')[^1].Trim('"');
            return parts[^1] == "DESC" ? "-" + name : name;
        });
        Assert.Equal(expected, keys);
    }

    private static RoleManager<GhaylRole> CreateRoleManager(IRoleStore<GhaylRole> store) =>
        new(store, [], new UpperInvariantLookupNormalizer(), new IdentityErrorDescriber(),
            NullLogger<RoleManager<GhaylRole>>.Instance);

    private sealed class DirectoryDb : IDisposable
    {
        private readonly SqliteConnection connection = new("Data Source=:memory:");
        public ReadProbe Probe { get; } = new();
        public IdentityDbContext Context { get; }
        public IQueryableRoleStore<GhaylRole> RoleStore { get; } = Substitute.For<IQueryableRoleStore<GhaylRole>>();
        public IQueryableUserStore<GhaylUser> UserStore { get; } = Substitute.For<IQueryableUserStore<GhaylUser>>();
        public IUserPermissionService Permissions { get; } = Substitute.For<IUserPermissionService>();
        public IRequestContext Request { get; } = Substitute.For<IRequestContext>();
        public RoleManager<GhaylRole> RoleManager { get; }
        public UserManager<GhaylUser> UserManager { get; }
        public RoleService Roles { get; }
        public SearchUsersQueryHandler Users { get; }

        private DirectoryDb()
        {
            Context = NewContext(Tenant);
            Assert.Equal(Tenant, Context.TenantInfo?.Id);
            RoleStore.Roles.Returns(Context.Roles);
            RoleManager = CreateRoleManager(RoleStore);
            Roles = CreateRoles(RoleManager, Tenant, Tenant);

            UserStore.Users.Returns(Context.Users);
            UserManager = new UserManager<GhaylUser>(UserStore, Options.Create(new IdentityOptions()),
                new PasswordHasher<GhaylUser>(), [], [], new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(), Substitute.For<IServiceProvider>(), NullLogger<UserManager<GhaylUser>>.Instance);
            Users = new SearchUsersQueryHandler(UserManager, Context, Request);
        }

        private static IMultiTenantContextAccessor<AppTenantInfo> Accessor(string? tenant)
        {
            var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
            var info = tenant is null ? null : new AppTenantInfo(tenant, tenant);
            var context = Substitute.For<IMultiTenantContext<AppTenantInfo>>();
            context.TenantInfo.Returns(info);
            ((IMultiTenantContext)context).TenantInfo.Returns(info);
            accessor.MultiTenantContext.Returns(context);
            ((IMultiTenantContextAccessor)accessor).MultiTenantContext.Returns(context);
            return accessor;
        }

        public IdentityDbContext NewContext(string? tenant)
        {
            var options = new DbContextOptionsBuilder<IdentityDbContext>()
                .UseSqlite(connection)
                .AddInterceptors(Probe)
                .Options;
            return new IdentityDbContext(Accessor(tenant), options,
                Options.Create(new DatabaseOptions()), Substitute.For<IHostEnvironment>());
        }

        public IdentityDbContext TranslationContext()
        {
            // No endpoint is configured. All connection opens are intercepted before the provider.
            var options = new DbContextOptionsBuilder<IdentityDbContext>()
                .UseNpgsql()
                .AddInterceptors(new OfflineConnection(), Probe)
                .Options;
            return new IdentityDbContext(Accessor(Tenant), options,
                Options.Create(new DatabaseOptions()), Substitute.For<IHostEnvironment>());
        }

        public RoleService CreateRoles(RoleManager<GhaylRole> manager, string? tenant, string? actor,
            IdentityDbContext? context = null)
        {
            var user = Substitute.For<ICurrentUser>();
            user.GetTenant().Returns(actor);
            return new RoleService(manager, context ?? Context, Accessor(tenant), user, Permissions);
        }

        public Task ReadAsync(bool users, CancellationToken cancellationToken) =>
            users ? Users.Handle(new SearchUsersQuery { Sort = "IsActive,-Email" }, cancellationToken).AsTask()
                  : Roles.GetRolesAsync(search: "Analyst", cancellationToken: cancellationToken);

        public static async Task<DirectoryDb> OpenAsync(Uri? image = null)
        {
            var db = new DirectoryDb();
            try
            {
                await db.connection.OpenAsync(Token).ConfigureAwait(true);
                await db.Context.Database.EnsureCreatedAsync(Token).ConfigureAwait(true);
                await db.SeedAsync(image).ConfigureAwait(true);
                db.Probe.Enabled = true;
                return db;
            }
            catch
            {
                db.Dispose();
                throw;
            }
        }

        private async Task SeedAsync(Uri? image)
        {
            // Reverse equal keys in the seed. Stable pages must come from the SQL order.
            Context.Roles.AddRange(
                Role("r2", "Analyst", "audit_key"),
                Role("r1", "Analyst", "100% review"),
                Role("r0", null, "Medallist"),
                Role("r5", "auditXkey", null),
                Role("r4", "Zed", null),
                Role("r3", "Reader", "العربية"));
            Context.Users.AddRange(
                User("u6", "Amal", "Rami", "azure~%_[", "fig", false, true),
                User("u5", "زيد", null, "delta", "elm", true, true),
                User("u4", null, "Saleh", "south", "dew", false, false),
                User("u3", "Amal", "Rami", "east", "birch", false, true),
                User("u2", "Amal", "Rami", "west", "ash", true, false),
                User("u1", "Amal", "Saleh", "north", "cedar", true, true, image));
            Context.UserRoles.AddRange(
                Link("u2", "r1"), Link("u3", "r1"), Link("u5", "r1"),
                Link("u2", "r2"), Link("u1", "r2"));
            await Context.SaveChangesAsync(Token).ConfigureAwait(true);
            Assert.Equal(Tenant, Context.Entry(Context.Users.Local.First()).Property<string>("TenantId").CurrentValue);
            Assert.Equal(Tenant, Context.Entry(Context.Roles.Local.First()).Property<string>("TenantId").CurrentValue);
            Context.ChangeTracker.Clear();

            using var other = NewContext("dune");
            other.Roles.Add(Role("foreign", "Analyst", "foreign-only"));
            other.Users.Add(User("visitor", "Amal", "Rami", "foreign-only", "cedar", true, true));
            other.UserRoles.Add(Link("visitor", "foreign"));
            await other.SaveChangesAsync(Token).ConfigureAwait(true);
            Assert.Equal("dune", other.Entry(other.Roles.Local.Single()).Property<string>("TenantId").CurrentValue);
        }

        private static IdentityUserRole<string> Link(string user, string role) =>
            new() { UserId = user, RoleId = role };

        private static GhaylRole Role(string id, string? name, string? description) =>
            new(name ?? "pending", description) { Id = id, Name = name, NormalizedName = "INDEX-MARKER-" + id };

        private static GhaylUser User(string id, string? first, string? last, string login,
            string email, bool active, bool confirmed, Uri? image = null) => new()
        {
            Id = id,
            FirstName = first,
            LastName = last,
            UserName = login,
            NormalizedUserName = login.ToUpperInvariant(),
            Email = email + "@example.test",
            NormalizedEmail = email.ToUpperInvariant() + "@EXAMPLE.TEST",
            EmailConfirmed = confirmed,
            IsActive = active,
            TwoFactorEnabled = true,
            PhoneNumber = "5550100",
            ImageUrl = image
        };

        public void Dispose()
        {
            RoleManager.Dispose();
            UserManager.Dispose();
            Context.Dispose();
            connection.Dispose();
        }
    }

    private sealed record Read(string Sql, Dictionary<string, object?> Values, CancellationToken CallerToken);

    private sealed class OfflineConnection : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result) =>
            throw new InvalidOperationException("Unexpected synchronous connection");

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(InterceptionResult.Suppress());
    }

    private sealed class ReadProbe : DbCommandInterceptor
    {
        public bool Enabled { get; set; }
        public List<Read> Reads { get; } = [];
        public Action<int>? BeforeRead { get; set; }
        public long? CountOverride { get; set; }

        public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result) =>
            Enabled ? throw new InvalidOperationException("Unexpected synchronous read") : result;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (!Enabled)
            {
                return ValueTask.FromResult(result);
            }

            var values = command.Parameters.Cast<DbParameter>().ToDictionary(p => p.ParameterName, p => p.Value);
            Reads.Add(new Read(command.CommandText, values, cancellationToken));
            BeforeRead?.Invoke(Reads.Count);
            if (CountOverride is long count && command.CommandText.Contains("COUNT(", StringComparison.OrdinalIgnoreCase))
            {
                // Replace only the aggregate result, keeping EF's translation and both execution paths.
                using var table = new DataTable { Locale = CultureInfo.InvariantCulture };
                table.Columns.Add("Total", typeof(long));
                table.Rows.Add(count);
                result = InterceptionResult<DbDataReader>.SuppressWithResult(table.CreateDataReader());
            }

            return ValueTask.FromResult(result);
        }
    }
}
