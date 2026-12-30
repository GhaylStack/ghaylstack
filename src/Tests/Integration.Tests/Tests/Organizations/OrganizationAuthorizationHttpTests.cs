using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Modules.Organizations.Contracts.v1;
using Integration.Tests.Infrastructure;
using Integration.Tests.Infrastructure.Extensions;
using static Integration.Tests.Infrastructure.OrganizationScenario;
using P = GhaylStack.Modules.Organizations.Contracts.Authorization.OrganizationsPermissions;

namespace Integration.Tests.Tests.Organizations;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class OrganizationAuthorizationHttpTests(GhaylWebApplicationFactory factory)
{
    private const string Base = "/api/v1/organizations";
    private const string Units = Base + "/units";
    private const string Tree = Units + "/tree";
    private const string Types = Base + "/types";
    private const string Capabilities = Base + "/capabilities";
    private readonly AuthHelper _auth = new(factory);
    private readonly OrganizationScenario _scenario = new(factory);
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    // Whole seconds round-trip through PostgreSQL. All grant boundaries are days away from the test.
    private readonly DateTimeOffset _now = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

    [Fact]
    public async Task Unit_capabilities_require_both_a_live_scope_and_the_current_role()
    {
        using var admin = await _auth.CreateRootAdminClientAsync(_ct);
        var type = await TypeAsync(admin);
        var parent = await UnitAsync(admin, type);
        var child = await UnitAsync(admin, type, parent);
        var actor = await _scenario.CreateUserAsync(admin, P.ManageMembers);
        using var editor = await _auth.CreateAuthenticatedClientAsync(actor.Email, TestConstants.DefaultPassword, ct: _ct);
        var selected = $"{Capabilities}?unitId={child}";
        var members = $"{Units}/{child}/memberships";

        (await ReadAsync<OrganizationCapabilities>(admin, Capabilities)).ShouldBe(new OrganizationCapabilities(false, false, true, true));
        (await ReadAsync<OrganizationCapabilities>(admin, selected)).ShouldBe(new OrganizationCapabilities(true, true, true, true));
        (await ReadAsync<OrganizationCapabilities>(editor, Capabilities)).ShouldBe(new OrganizationCapabilities(false, false, false, false));
        await ExpectAsync(editor, selected, HttpStatusCode.NotFound);

        await GrantAsync(admin, child, actor.Id, P.View);
        await CheckUnitAsync(editor, child, hierarchy: false, members: false);
        await ExpectAsync(editor, members, HttpStatusCode.NotFound);
        var hierarchy = await GrantAsync(admin, child, actor.Id, P.ManageHierarchy);
        await CheckUnitAsync(editor, child, hierarchy: true, members: false);
        await UnitAsync(editor, type, child);
        await GrantAsync(admin, child, actor.Id, P.ManageMembers);
        await CheckUnitAsync(editor, child, hierarchy: true, members: true);
        (await ReadAsync<MemberDto[]>(editor, members)).ShouldBeEmpty();
        await RevokeAsync(admin, child, hierarchy);
        await CheckUnitAsync(editor, child, hierarchy: false, members: true);

        // Reuse the same token. Removing the role leaves the View and ManageMembers grants in storage.
        await _scenario.RemoveTestRoleAsync(actor.Id);
        await CheckUnitAsync(editor, child, hierarchy: false, members: false);
        await ExpectAsync(editor, members, HttpStatusCode.Forbidden);
        var grants = await ReadAsync<GrantDto[]>(admin, $"{Units}/{child}/grants");
        grants.ShouldContain(g => g.Permission == P.ManageMembers && g.RevokedOnUtc == null);
    }

    [Fact]
    public async Task Moving_a_branch_preserves_direct_access_and_redacts_the_new_parent_from_history()
    {
        using var admin = await _auth.CreateRootAdminClientAsync(_ct);
        var type = await TypeAsync(admin);
        var source = await UnitAsync(admin, type);
        var destination = await UnitAsync(admin, type);
        var branch = await UnitAsync(admin, type, source);
        var leaf = await UnitAsync(admin, type, branch);
        var actor = await _scenario.CreateUserAsync(admin);
        using var editor = await _auth.CreateAuthenticatedClientAsync(actor.Email, TestConstants.DefaultPassword, ct: _ct);
        var direct = await GrantAsync(admin, branch, actor.Id, P.View);
        var initial = (await ReadAsync<UnitDto[]>(editor, Tree)).Single();
        initial.Id.ShouldBe(branch);
        initial.ParentId.ShouldBeNull();
        (await ReadAsync<UnitDto>(editor, $"{Units}/{branch}")).ParentId.ShouldBeNull();

        await GrantAsync(admin, source, actor.Id, P.View, descendants: true);
        await GrantAsync(admin, source, actor.Id, P.ManageHierarchy, descendants: true);
        var tree = await ReadAsync<UnitDto[]>(editor, Tree);
        tree.Length.ShouldBe(3);
        tree.Single(u => u.Id == branch).ParentId.ShouldBe(source);
        tree.Single(u => u.Id == leaf).ParentId.ShouldBe(branch);
        await CheckUnitAsync(editor, leaf, hierarchy: true, members: false);

        using var move = await MoveAsync(admin, branch, destination);
        move.StatusCode.ShouldBe(HttpStatusCode.OK);
        await CheckUnitAsync(editor, branch, hierarchy: false, members: false);
        await ExpectAsync(editor, $"{Capabilities}?unitId={leaf}", HttpStatusCode.NotFound);
        var after = await ReadAsync<UnitDto[]>(editor, Tree);
        after.Length.ShouldBe(2);
        after.ShouldContain(u => u.Id == source);
        after.Single(u => u.Id == branch).ParentId.ShouldBeNull();
        var history = $"{Units}/{branch}/history";
        var original = (await ReadAsync<ChangeDto[]>(admin, history)).Single(c => c.Action == "Moved");
        original.PreviousParentId.ShouldBe(source);
        original.NewParentId.ShouldBe(destination);
        var visible = (await ReadAsync<ChangeDto[]>(editor, history)).Single(c => c.Id == original.Id);
        visible.PreviousParentId.ShouldBe(source);
        visible.NewParentId.ShouldBeNull();
        await RevokeAsync(admin, branch, direct);
        await ExpectAsync(editor, history, HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Search_intersects_scope_type_activity_and_text_before_counting_and_paging()
    {
        using var admin = await _auth.CreateRootAdminClientAsync(_ct);
        var type = await TypeAsync(admin);
        var marker = Guid.NewGuid().ToString("N");
        var actor = await _scenario.CreateUserAsync(admin);
        using var viewer = await _auth.CreateAuthenticatedClientAsync(actor.Email, TestConstants.DefaultPassword, ct: _ct);

        async Task<Guid> CreateAsync(int sortOrder, Guid typeId, Guid? parentId, string name, string? arabicName = null) =>
            await PostIdAsync(admin, "units", new { sortOrder, typeId, parentId, name, arabicName, code = Guid.NewGuid().ToString("N") });

        var hidden = await CreateAsync(1, type, null, marker);
        var branch = await CreateAsync(2, type, hidden, "Regional office");
        var inactive = await CreateAsync(3, type, branch, marker);
        using var deactivate = await admin.PutAsJsonAsync($"{Units}/{inactive}/activity", new { id = inactive, isActive = false }, _ct);
        deactivate.StatusCode.ShouldBe(HttpStatusCode.OK);
        await CreateAsync(4, await TypeAsync(admin), branch, marker);
        var first = await CreateAsync(5, type, branch, marker);
        var second = await CreateAsync(6, type, branch, "Office", $"مكتب {marker}");
        await GrantAsync(admin, branch, actor.Id, P.View, descendants: true);
        await GrantAsync(admin, first, actor.Id, P.View);

        var filter = $"{Units}?search=%20{marker}%20&typeId={type}&isActive=true&pageSize=1";
        var one = await ReadAsync<UnitPage>(viewer, filter + "&pageNumber=1");
        one.TotalCount.ShouldBe(2);
        one.Items.Single().Id.ShouldBe(first);
        // The parent is visible even when it does not match the text filter.
        one.Items.Single().ParentId.ShouldBe(branch);
        var two = await ReadAsync<UnitPage>(viewer, filter + "&pageNumber=2");
        two.TotalCount.ShouldBe(2);
        two.Items.Single().Id.ShouldBe(second);
        var past = await ReadAsync<UnitPage>(viewer, filter + "&pageNumber=3");
        past.TotalCount.ShouldBe(2);
        past.Items.ShouldBeEmpty();
        var archived = await ReadAsync<UnitPage>(viewer, $"{Units}?typeId={type}&isActive=false&pageNumber=1&pageSize=10");
        archived.TotalCount.ShouldBe(1);
        archived.Items.Single().Id.ShouldBe(inactive);
        var all = await ReadAsync<UnitPage>(viewer, $"{Units}?typeId={type}&pageNumber=1&pageSize=10");
        all.Items.Select(u => u.Id).ShouldBe(new[] { branch, inactive, first, second });
        all.Items[0].ParentId.ShouldBeNull();
    }

    [Fact]
    public async Task Grant_history_requires_admin_and_preserves_expired_scheduled_and_revoked_rows_per_unit()
    {
        using var admin = await _auth.CreateRootAdminClientAsync(_ct);
        var type = await TypeAsync(admin);
        var unit = await UnitAsync(admin, type);
        var other = await UnitAsync(admin, type);
        var target = await _scenario.CreateUserAsync(admin);
        using var viewer = await _auth.CreateAuthenticatedClientAsync(target.Email, TestConstants.DefaultPassword, ct: _ct);
        var actor = await _scenario.CreateUserAsync(admin, P.AccessAll, P.ManageGrants);
        using var staff = await _auth.CreateAuthenticatedClientAsync(actor.Email, TestConstants.DefaultPassword, ct: _ct);
        var permissions = await ReadAsync<string[]>(staff, TestConstants.IdentityBasePath + "/permissions");
        permissions.ShouldContain(P.AccessAll);
        permissions.ShouldContain(P.ManageGrants);
        await CheckUnitAsync(staff, unit, hierarchy: true, members: false);
        var history = $"{Units}/{unit}/grants";
        var selected = $"{Capabilities}?unitId={unit}";

        var scheduled = await GrantAsync(admin, unit, target.Id, P.View, fromDays: 2);
        var expired = await GrantAsync(admin, unit, target.Id, P.View, descendants: true, fromDays: -5, untilDays: -3);
        await GrantAsync(admin, other, target.Id, P.View);
        await ExpectAsync(viewer, selected, HttpStatusCode.NotFound);
        var live = await GrantAsync(admin, unit, target.Id, P.View);
        await ExpectAsync(staff, history, HttpStatusCode.Forbidden);
        using var denied = await staff.PostAsync($"{history}/{live}/revoke", null, _ct);
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        using var wrongUnit = await admin.PostAsync($"{Units}/{other}/grants/{live}/revoke", null, _ct);
        wrongUnit.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await CheckUnitAsync(viewer, unit, hierarchy: false, members: false);

        await RevokeAsync(admin, unit, live);
        await ExpectAsync(viewer, selected, HttpStatusCode.NotFound);
        var rows = await ReadAsync<GrantDto[]>(admin, history);
        rows.Select(g => g.Id).ShouldBe(new[] { scheduled, live, expired });
        rows[0].ShouldBe(new GrantDto(scheduled, target.Id, P.View, false, _now.AddDays(2), null, null));
        rows[1].RevokedOnUtc.ShouldNotBeNull();
        rows[2].ShouldBe(new GrantDto(expired, target.Id, P.View, true, _now.AddDays(-5), _now.AddDays(-3), null));
        await RevokeAsync(admin, unit, live);
        (await ReadAsync<GrantDto[]>(admin, history)).ShouldBe(rows);
        var changes = await ReadAsync<ChangeDto[]>(admin, $"{Units}/{unit}/history");
        changes.Count(c => c.Action == "GrantRevoked").ShouldBe(1);
    }

    [Fact]
    public async Task Missing_recipient_permission_and_disabled_account_leave_no_grant_or_history_entry()
    {
        using var admin = await _auth.CreateRootAdminClientAsync(_ct);
        var unit = await UnitAsync(admin, await TypeAsync(admin));
        var subject = await _scenario.CreateUserAsync(admin);
        var path = $"{Units}/{unit}/grants";
        var command = new AddScopeGrantCommand(unit, subject.Id, P.ManageMembers, false, _now.AddDays(-1), null);
        using var unqualified = await admin.PostAsJsonAsync(path, command, _ct);
        unqualified.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        using var disabled = await admin.PatchAsJsonAsync($"{TestConstants.IdentityBasePath}/users/{subject.Id}",
            new { activateUser = false }, _ct);
        disabled.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        using var inactive = await admin.PostAsJsonAsync(path, command with { Permission = P.View }, _ct);
        inactive.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await ReadAsync<GrantDto[]>(admin, path)).ShouldBeEmpty();
        (await ReadAsync<ChangeDto[]>(admin, $"{Units}/{unit}/history")).Single().Action.ShouldBe("Created");
    }

    [Fact]
    public async Task Removing_basic_view_denies_directory_reads_on_an_existing_session_with_hierarchy_permission()
    {
        using var admin = await _auth.CreateRootAdminClientAsync(_ct);
        var unit = await UnitAsync(admin, await TypeAsync(admin));
        var actor = await _scenario.CreateUserAsync(admin);
        using var editor = await _auth.CreateAuthenticatedClientAsync(actor.Email, TestConstants.DefaultPassword, ct: _ct);
        using var anonymous = factory.CreateClient();
        anonymous.DefaultRequestHeaders.Add("tenant", TestConstants.RootTenantId);
        await GrantAsync(admin, unit, actor.Id, P.View);
        await GrantAsync(admin, unit, actor.Id, P.ManageHierarchy);
        await CheckUnitAsync(editor, unit, hierarchy: true, members: false);

        using var change = await admin.PostAsJsonAsync($"{TestConstants.IdentityBasePath}/users/{actor.Id}/roles",
            new { userId = actor.Id, userRoles = new[] { new { roleName = RoleConstants.Basic, enabled = false } } }, _ct);
        change.StatusCode.ShouldBe(HttpStatusCode.OK);
        var permissions = await ReadAsync<string[]>(editor, TestConstants.IdentityBasePath + "/permissions");
        permissions.ShouldContain(P.ManageHierarchy);
        permissions.ShouldNotContain(P.View);
        foreach (var path in new[] { Capabilities, $"{Capabilities}?unitId={unit}", Types, Tree,
            Units + "?pageNumber=1&pageSize=10", $"{Units}/{unit}", $"{Units}/{unit}/history", $"{Units}/{unit}/grants" })
        {
            await ExpectAsync(anonymous, path, HttpStatusCode.Unauthorized);
            await ExpectAsync(editor, path, HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Identical_unit_codes_and_type_names_remain_isolated_between_tenant_administrators()
    {
        using var root = await _auth.CreateRootAdminClientAsync(_ct);
        var tenant = $"org{Guid.NewGuid():N}"[..15];
        using var other = await HttpTestTenant.CreateAdminAsync(root, _auth, tenant, _ct);
        var marker = Guid.NewGuid().ToString("N");
        var rootMember = await _scenario.CreateUserAsync(root);
        var otherMember = await Sessions.IdentityUserSeeder.CreateLoginableUserAsync(factory, other, "org", tenant);

        async Task<(Guid Type, Guid Unit, Guid Grant)> SeedAsync(HttpClient client, Guid userId)
        {
            var typeId = await PostIdAsync(client, "types", new { name = marker });
            var unit = await PostIdAsync(client, "units", new { typeId, name = marker, code = marker });
            return (typeId, unit, await GrantAsync(client, unit, userId, P.View));
        }

        var a = await SeedAsync(root, rootMember.Id);
        var b = await SeedAsync(other, Guid.Parse(otherMember.UserId));
        a.Unit.ShouldNotBe(b.Unit);
        foreach (var (client, own, foreign) in new[] { (root, a, b), (other, b, a) })
        {
            var types = await ReadAsync<UnitTypeDto[]>(client, Types);
            types.Single(t => t.Name == marker).Id.ShouldBe(own.Type);
            var tree = await ReadAsync<UnitDto[]>(client, Tree);
            tree.Single(u => u.Code == marker).Id.ShouldBe(own.Unit);
            var page = await ReadAsync<UnitPage>(client, $"{Units}?search={marker}&pageNumber=1&pageSize=10");
            page.TotalCount.ShouldBe(1);
            page.Items.Single().Id.ShouldBe(own.Unit);
            var selected = await ReadAsync<OrganizationCapabilities>(client, $"{Capabilities}?unitId={own.Unit}");
            selected.ShouldBe(new OrganizationCapabilities(true, true, true, true));
            (await ReadAsync<GrantDto[]>(client, $"{Units}/{own.Unit}/grants")).Single().Id.ShouldBe(own.Grant);
            await ExpectAsync(client, $"{Capabilities}?unitId={foreign.Unit}", HttpStatusCode.NotFound);
            await ExpectAsync(client, $"{Units}/{foreign.Unit}/grants", HttpStatusCode.NotFound);
            using var revoke = await client.PostAsync($"{Units}/{foreign.Unit}/grants/{foreign.Grant}/revoke", null, _ct);
            revoke.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }
        (await ReadAsync<GrantDto[]>(root, $"{Units}/{a.Unit}/grants")).Single().RevokedOnUtc.ShouldBeNull();
        (await ReadAsync<GrantDto[]>(other, $"{Units}/{b.Unit}/grants")).Single().RevokedOnUtc.ShouldBeNull();

        // Keep the signed root token and override only the tenant header on these two requests.
        foreach (var path in new[] { $"{Capabilities}?unitId={b.Unit}", $"{Units}/{b.Unit}/grants" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("tenant", tenant);
            using var denied = await root.SendAsync(request, _ct);
            denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }
    }

    private Task<Guid> GrantAsync(HttpClient admin, Guid unit, Guid subject, string permission,
        bool descendants = false, int fromDays = -1, int? untilDays = null) =>
        PostIdAsync(admin, $"units/{unit}/grants", new AddScopeGrantCommand(unit, subject, permission, descendants,
            _now.AddDays(fromDays), untilDays is { } end ? _now.AddDays(end) : null));

    private async Task RevokeAsync(HttpClient admin, Guid unit, Guid grant)
    {
        using var response = await admin.PostAsync($"{Units}/{unit}/grants/{grant}/revoke", null, _ct);
        (await response.DeserializeAsync<Guid>(_ct)).ShouldBe(grant);
    }

    private async Task CheckUnitAsync(HttpClient client, Guid unit, bool hierarchy, bool members)
    {
        var result = await ReadAsync<OrganizationCapabilities>(client, $"{Capabilities}?unitId={unit}");
        result.ShouldBe(new OrganizationCapabilities(hierarchy, members, ManageGrants: false, ManageRoots: false));
    }

    private async Task<T> ReadAsync<T>(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK, path);
        return await response.DeserializeAsync<T>(_ct);
    }

    private async Task ExpectAsync(HttpClient client, string path, HttpStatusCode status)
    {
        using var response = await client.GetAsync(path, _ct);
        response.StatusCode.ShouldBe(status, path);
    }
}
