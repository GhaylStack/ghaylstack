using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Modules.Organizations.Contracts.v1;
using NSubstitute;
using Shouldly;
using Xunit;
using static Organizations.Tests.OrganizationAuthorizationFixture;
using P = GhaylStack.Modules.Organizations.Contracts.Authorization.OrganizationsPermissions;

namespace Organizations.Tests;

public sealed class OrganizationCapabilitiesTests
{
    private static readonly string[] AdminChecks = [P.View, P.AccessAll, RoleLookup, P.ManageHierarchy, P.ManageGrants];

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Admin_without_a_unit_checks_both_tenant_permissions_independently(bool hierarchy, bool grants)
    {
        using var scope = new OrganizationAuthorizationFixture();
        if (!hierarchy) scope.Permissions.Remove(P.ManageHierarchy);
        if (!grants) scope.Permissions.Remove(P.ManageGrants);

        var result = await scope.Handler.Handle(new(null), scope.Token);

        result.ShouldBe(new OrganizationCapabilities(false, false, grants, hierarchy));
        scope.Calls.ShouldBe(AdminChecks);
    }

    [Theory]
    [InlineData(false, RoleConstants.Admin, true)]
    [InlineData(true, RoleConstants.Admin, false)]
    [InlineData(true, RoleConstants.Basic, true)]
    [InlineData(true, "admin", true)]
    public async Task Tenant_permissions_are_skipped_without_both_access_all_and_an_enabled_admin_role(
        bool accessAll, string role, bool enabled)
    {
        using var scope = new OrganizationAuthorizationFixture();
        if (!accessAll) scope.Permissions.Remove(P.AccessAll);
        scope.Roles[0].RoleName = role;
        scope.Roles[0].Enabled = enabled;

        var result = await scope.Handler.Handle(new(null), scope.Token);

        result.ShouldBe(new OrganizationCapabilities(false, false, false, false));
        scope.Calls.ShouldBe(accessAll ? AdminChecks[..3] : AdminChecks[..2]);
    }

    [Fact]
    public async Task Null_query_is_rejected_before_caller_or_permission_lookup()
    {
        using var scope = new OrganizationAuthorizationFixture();
        var error = await Assert.ThrowsAsync<ArgumentNullException>(() => scope.Handler.Handle(null!, scope.Token).AsTask());
        error.ParamName.ShouldBe("query");
        scope.Caller.ReceivedCalls().ShouldBeEmpty();
        scope.Calls.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null, null, true)]
    [InlineData("", "", true)]
    [InlineData(Local, null, true)]
    [InlineData(Local, "globex", true)]
    [InlineData(Local, "ACME", true)]
    [InlineData(Local, Local, false)]
    public async Task An_unresolved_or_mismatched_identity_stops_before_any_lookup(
        string? tenant, string? claimed, bool authenticated)
    {
        using var scope = new OrganizationAuthorizationFixture(tenant);
        scope.Caller.GetTenant().Returns(claimed);
        scope.Caller.IsAuthenticated().Returns(authenticated);

        await Assert.ThrowsAsync<ForbiddenException>(() => scope.Handler.Handle(new(Guid.NewGuid()), scope.Token).AsTask());
        scope.Caller.DidNotReceive().GetUserId();
        scope.Calls.ShouldBeEmpty();
    }

    [Fact]
    public async Task Denial_of_view_precedes_any_administrative_or_unit_lookup()
    {
        using var scope = new OrganizationAuthorizationFixture();
        scope.Permissions.Remove(P.View);
        await Assert.ThrowsAsync<ForbiddenException>(() => scope.Handler.Handle(new(Guid.NewGuid()), scope.Token).AsTask());
        scope.Calls.ShouldBe([P.View]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Scoped_management_requires_separate_live_decisions_for_the_requested_unit(bool hierarchy, bool members)
    {
        using var scope = new OrganizationAuthorizationFixture();
        var unit = Guid.NewGuid();
        scope.Permissions.Remove(P.AccessAll);
        scope.Rows.Enqueue([true]);
        scope.Rows.Enqueue([hierarchy]);
        scope.Rows.Enqueue([members]);

        var result = await scope.Handler.Handle(new(unit), scope.Token);

        result.ShouldBe(new OrganizationCapabilities(hierarchy, members, false, false));
        scope.Calls.ShouldBe([P.View, P.AccessAll, P.View, P.AccessAll, Read,
            P.ManageHierarchy, P.AccessAll, Read, P.ManageMembers, P.AccessAll, Read]);
        string[] permissions = [P.View, P.ManageHierarchy, P.ManageMembers];
        foreach (var (index, query) in scope.Queries.Index())
        {
            Assert.Contains(unit, query.Parameters);
            Assert.Contains(scope.Actor, query.Parameters);
            Assert.Contains(permissions[index], query.Parameters);
            Assert.Contains("WITH RECURSIVE", query.Sql, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Admin_unit_flags_follow_the_unit_permissions_even_when_grant_management_is_allowed()
    {
        using var scope = new OrganizationAuthorizationFixture();
        scope.Permissions.Remove(P.ManageHierarchy);
        var unit = Guid.NewGuid();
        scope.Rows.Enqueue([true]);
        scope.Rows.Enqueue([true]);

        var result = await scope.Handler.Handle(new(unit), scope.Token);

        result.ShouldBe(new OrganizationCapabilities(false, true, true, false));
        scope.Calls.ShouldBe([.. AdminChecks, P.View, P.AccessAll, Read, P.ManageHierarchy, P.ManageMembers, P.AccessAll, Read]);
        Assert.All(scope.Queries, query => Assert.Contains(unit, query.Parameters));
    }

    [Fact]
    public async Task A_unit_without_view_scope_is_hidden_before_either_management_lookup()
    {
        using var scope = new OrganizationAuthorizationFixture();
        scope.Permissions.Remove(P.AccessAll);
        scope.Rows.Enqueue([false]);
        var unit = Guid.NewGuid();

        var error = await Assert.ThrowsAsync<CustomException>(() => scope.Handler.Handle(new(unit), scope.Token).AsTask());

        error.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        error.MessageKey.ShouldBe("Organizations.Missing");
        scope.Calls.ShouldBe([P.View, P.AccessAll, P.View, P.AccessAll, Read]);
        Assert.Contains(unit, Assert.Single(scope.Queries).Parameters);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task An_identity_service_failure_stops_at_the_faulted_decision(int step)
    {
        using var scope = new OrganizationAuthorizationFixture();
        var failure = new InvalidOperationException("Identity lookup failed.");
        scope.BeforeDecision = check => check == AdminChecks[step - 1] ? Task.FromException(failure) : Task.CompletedTask;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => scope.Handler.Handle(new(Guid.NewGuid()), scope.Token).AsTask());
        error.ShouldBeSameAs(failure);
        scope.Calls.ShouldBe(AdminChecks[..step]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task Caller_cancellation_during_authorization_stops_without_a_partial_result(int step)
    {
        using var scope = new OrganizationAuthorizationFixture();
        scope.BeforeDecision = check => check == AdminChecks[step - 1] ? scope.Cancellation.CancelAsync() : Task.CompletedTask;

        var pending = scope.Handler.Handle(new(Guid.NewGuid()), scope.Token).AsTask();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        error.CancellationToken.ShouldBe(scope.Token);
        pending.IsCanceled.ShouldBeTrue();
        scope.Calls.ShouldBe(AdminChecks[..step]);
    }
}
