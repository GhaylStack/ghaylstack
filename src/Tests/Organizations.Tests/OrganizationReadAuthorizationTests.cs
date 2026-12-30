using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Organizations.Contracts.v1;
using GhaylStack.Modules.Organizations.Features.v1.GetScopeGrants;
using GhaylStack.Modules.Organizations.Features.v1.GetUnitTree;
using GhaylStack.Modules.Organizations.Features.v1.ListUnitTypes;
using GhaylStack.Modules.Organizations.Features.v1.SearchUnits;
using NSubstitute;
using Shouldly;
using Xunit;
using static Organizations.Tests.OrganizationAuthorizationFixture;
using P = GhaylStack.Modules.Organizations.Contracts.Authorization.OrganizationsPermissions;

namespace Organizations.Tests;

public sealed class OrganizationReadAuthorizationTests
{
    [Theory]
    [InlineData(false, true, true, 1)]
    [InlineData(true, false, true, 2)]
    [InlineData(true, true, false, 3)]
    public async Task Grant_listing_requires_management_access_all_and_an_enabled_admin_before_reading_a_unit(
        bool manage, bool accessAll, bool enabled, int checks)
    {
        using var scope = new OrganizationAuthorizationFixture();
        if (!manage) scope.Permissions.Remove(P.ManageGrants);
        if (!accessAll) scope.Permissions.Remove(P.AccessAll);
        scope.Roles[0].Enabled = enabled;
        var handler = new GetScopeGrantsQueryHandler(scope.Db, scope.Access);

        await Assert.ThrowsAsync<ForbiddenException>(() => handler.Handle(new(Guid.NewGuid()), scope.Token).AsTask());
        string[] required = [P.ManageGrants, P.AccessAll, RoleLookup];
        scope.Calls.ShouldBe(required[..checks]);
    }

    [Fact]
    public async Task A_missing_unit_ends_the_authorized_request_before_grants_are_queried()
    {
        using var scope = new OrganizationAuthorizationFixture();
        var handler = new GetScopeGrantsQueryHandler(scope.Db, scope.Access);
        var unit = Guid.NewGuid();
        scope.Rows.Enqueue([false]);

        var error = await Assert.ThrowsAsync<CustomException>(() => handler.Handle(new(unit), scope.Token).AsTask());

        error.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        error.MessageKey.ShouldBe("Organizations.Missing");
        scope.Calls.ShouldBe([P.ManageGrants, P.AccessAll, RoleLookup, Read]);
        Assert.Contains(unit, Assert.Single(scope.Queries).Parameters);
    }

    [Fact]
    public async Task Grant_history_binds_both_reads_to_the_requested_unit_and_projects_revocation()
    {
        using var scope = new OrganizationAuthorizationFixture();
        var handler = new GetScopeGrantsQueryHandler(scope.Db, scope.Access);
        var unit = Guid.NewGuid();
        var id = Guid.NewGuid();
        var subject = Guid.NewGuid();
        var start = DateTimeOffset.UnixEpoch;
        var end = start.AddDays(7);
        var revoked = start.AddDays(1);
        scope.Rows.Enqueue([true]);
        scope.Rows.Enqueue([id, subject, P.View, true, start, end, revoked]);

        var result = await handler.Handle(new(unit), scope.Token);

        Assert.Single(result).ShouldBe(new GrantDto(id, subject, P.View, true, start, end, revoked));
        scope.Calls.ShouldBe([P.ManageGrants, P.AccessAll, RoleLookup, Read, Read]);
        Assert.All(scope.Queries, query => Assert.Contains(unit, query.Parameters));
        Assert.Contains("OrganizationUnitId", scope.Queries[1].Sql, StringComparison.Ordinal);
        Assert.Contains("ValidFromUtc\" DESC", scope.Queries[1].Sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tree_and_type_reads_reject_a_caller_from_another_tenant_before_permission_lookup()
    {
        using var scope = new OrganizationAuthorizationFixture();
        scope.Caller.GetTenant().Returns("globex");
        var tree = new GetUnitTreeQueryHandler(scope.Access);
        var types = new ListUnitTypesQueryHandler(scope.Db, scope.Access);

        await Assert.ThrowsAsync<ForbiddenException>(() => tree.Handle(new(), scope.Token).AsTask());
        await Assert.ThrowsAsync<ForbiddenException>(() => types.Handle(new(), scope.Token).AsTask());
        scope.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Viewing_tenant_unit_types_does_not_require_administrative_permissions()
    {
        using var scope = new OrganizationAuthorizationFixture();
        scope.Permissions.IntersectWith([P.View]);
        var id = Guid.NewGuid();
        scope.Rows.Enqueue([id, "Department", "قسم"]);

        var result = await new ListUnitTypesQueryHandler(scope.Db, scope.Access).Handle(new(), scope.Token);

        Assert.Single(result).ShouldBe(new UnitTypeDto(id, "Department", "قسم"));
        scope.Calls.ShouldBe([P.View, Read]);
    }

    [Fact]
    public async Task Tree_translation_applies_view_scope_to_both_rows_and_parent_visibility()
    {
        using var scope = new OrganizationAuthorizationFixture();
        scope.Permissions.IntersectWith([P.View]);
        var id = Guid.NewGuid();
        var parent = Guid.NewGuid();
        var type = Guid.NewGuid();
        scope.Rows.Enqueue([id, parent, type, "A1", "Office", "مكتب", "North", true, 1]);

        var result = await new GetUnitTreeQueryHandler(scope.Access).Handle(new(), scope.Token);

        Assert.Single(result).ShouldBe(new UnitDto(id, parent, type, "A1", "Office", "مكتب", "North", true, 1));
        scope.Calls.ShouldBe([P.View, P.AccessAll, Read]);
        var query = Assert.Single(scope.Queries);
        Assert.Contains(scope.Actor, query.Parameters);
        Assert.Contains(P.View, query.Parameters);
        query.Sql.Split("WITH RECURSIVE", StringSplitOptions.None).Length.ShouldBe(3);
    }

    [Fact]
    public async Task Search_count_and_page_keep_actor_scope_and_the_same_trimmed_term()
    {
        using var scope = new OrganizationAuthorizationFixture();
        scope.Permissions.IntersectWith([P.View]);
        var id = Guid.NewGuid();
        var type = Guid.NewGuid();
        scope.Rows.Enqueue([1]);
        scope.Rows.Enqueue([id, Guid.NewGuid(), type, "A1", "Office", "مكتب", "North", true, 1]);

        var result = await new SearchUnitsQueryHandler(scope.Access).Handle(new(" Office ", type, true), scope.Token);

        result.TotalCount.ShouldBe(1);
        Assert.Single(result.Items).Id.ShouldBe(id);
        scope.Calls.ShouldBe([P.View, P.AccessAll, Read, Read]);
        foreach (var query in scope.Queries)
        {
            Assert.Contains(scope.Actor, query.Parameters);
            Assert.Contains(P.View, query.Parameters);
            Assert.Contains(type, query.Parameters);
            Assert.Contains(query.Parameters.OfType<string>(), value => value.Trim('%') == "Office");
        }
    }

    [Theory]
    [InlineData("globex", P.View)]
    [InlineData("", P.View)]
    [InlineData(Local, P.AccessAll)]
    [InlineData(Local, P.ManageGrants)]
    public async Task Ineligible_tenants_and_unscopable_permissions_do_not_trigger_a_membership_lookup(
        string tenant, string permission)
    {
        using var scope = new OrganizationAuthorizationFixture();
        var result = await scope.Access.IsEligibleAsync(tenant, Guid.NewGuid(), Guid.NewGuid(), permission, scope.Token);
        result.ShouldBeFalse();
        scope.Calls.ShouldBeEmpty();
    }
}
