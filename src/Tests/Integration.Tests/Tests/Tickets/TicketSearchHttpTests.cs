using System.Text.Json;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Identity.Authorization;
using Integration.Tests.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using SearchItem = GhaylStack.Modules.Tickets.Contracts.Dtos.TicketDto;

namespace Integration.Tests.Tests.Tickets;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class TicketSearchHttpTests(GhaylWebApplicationFactory factory)
{
    private const string Tickets = TestConstants.TicketsBasePath + "/tickets";
    private const string View = "Permissions.Tickets.View";
    private readonly AuthHelper _auth = new(factory);
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public void Host_publishes_one_typed_search_with_group_and_endpoint_authorization()
    {
        var routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();
        var metadata = routes.Single(e => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == "SearchTickets").Metadata;
        metadata.GetOrderedMetadata<IAuthorizeData>().Count.ShouldBeGreaterThanOrEqualTo(2);
        metadata.GetMetadata<IAllowAnonymous>().ShouldBeNull();
        metadata.GetOrderedMetadata<IRequiredPermissionMetadata>().SelectMany(m => m.RequiredPermissions)
            .Distinct(StringComparer.Ordinal).Single().ShouldBe(View);
        metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>().Where(m => m.StatusCode == 200)
            .Select(m => m.Type).Distinct().Single().ShouldBe(typeof(PagedResponse<SearchItem>));
    }

    [Fact]
    public async Task Loss_of_view_blocks_the_same_session_before_query_binding_even_with_create_permission()
    {
        using var admin = await _auth.CreateRootAdminClientAsync(_ct);
        var actor = await new OrganizationScenario(factory).CreateUserAsync(admin, "Permissions.Tickets.Create");
        using var client = await _auth.CreateAuthenticatedClientAsync(actor.Email, TestConstants.DefaultPassword, ct: _ct);
        using var anonymous = factory.CreateClient();
        anonymous.DefaultRequestHeaders.Add("tenant", TestConstants.RootTenantId);
        const string malformed = Tickets + "?pageNumber=invalid&permission=" + View;
        using var before = await client.GetAsync(Tickets, _ct);
        before.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var invalid = await client.GetAsync(malformed, _ct);
        invalid.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        using var changed = await admin.PostAsJsonAsync($"{TestConstants.IdentityBasePath}/users/{actor.Id}/roles",
            new { userId = actor.Id, userRoles = new[] { new { roleName = RoleConstants.Basic, enabled = false } } }, _ct);
        changed.StatusCode.ShouldBe(HttpStatusCode.OK);
        var grants = await client.GetFromJsonAsync<string[]>(TestConstants.IdentityBasePath + "/permissions", _ct);
        grants!.ShouldContain("Permissions.Tickets.Create");
        grants!.ShouldNotContain(View);
        foreach (var path in new[] { Tickets, malformed })
        {
            using var challenge = await anonymous.GetAsync(path, _ct);
            challenge.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            using var denied = await client.GetAsync(path, _ct);
            denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Search_reports_pinned_targets_and_excludes_out_of_scope_units_from_the_count()
    {
        using var admin = await _auth.CreateRootAdminClientAsync(_ct);
        var unitId = await OrganizationScenario.UnitAsync(admin, await OrganizationScenario.TypeAsync(admin));
        var category = Guid.NewGuid().ToString("N");
        using var policy = await admin.PostAsJsonAsync(Tickets + "/sla/policies", new
        {
            category, unitId, priority = "Medium", name = "Support", active = true, expectedVersion = 0,
            firstResponseMinutes = 60, resolutionMinutes = 120, escalate = false
        }, _ct);
        policy.EnsureSuccessStatusCode();
        var policyId = await policy.Content.ReadFromJsonAsync<Guid>(_ct);
        var title = $"Support + R&D {category}";
        var id = await CreateAsync(admin, title, category);
        var query = $"?search={Uri.EscapeDataString(title)}&status=Open&priority=Medium&overdueOnly=false";
        var item = (await SearchAsync(admin, query, 1)).Single();
        item.GetProperty("id").GetGuid().ShouldBe(id);
        item.GetProperty("title").GetString().ShouldBe(title);
        item.GetProperty("status").GetString().ShouldBe("Open");
        item.GetProperty("priority").GetString().ShouldBe("Medium");
        item.GetProperty("assignedToUserId").ValueKind.ShouldBe(JsonValueKind.Null);
        var sla = item.GetProperty("sla");
        sla.GetProperty("policyId").GetGuid().ShouldBe(policyId);
        sla.GetProperty("unitId").GetGuid().ShouldBe(unitId);
        sla.GetProperty("version").GetInt32().ShouldBe(1);
        var targets = sla.GetProperty("targets").EnumerateArray();
        targets.Select(t => t.GetProperty("kind").GetString()!).Order(StringComparer.Ordinal)
            .ShouldBe(new[] { "FirstResponse", "Resolution" });

        var member = await Sessions.IdentityUserSeeder.CreateLoginableUserAsync(factory, admin, "search-member");
        using var viewer = await _auth.CreateAuthenticatedClientAsync(member.Email, member.Password, ct: _ct);
        (await SearchAsync(viewer, query, 0)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Query_tenant_cannot_redirect_a_search_for_identically_named_tickets()
    {
        using var root = await _auth.CreateRootAdminClientAsync(_ct);
        var a = $"ta{Guid.NewGuid():N}"[..14];
        var b = $"tb{Guid.NewGuid():N}"[..14];
        using var first = await HttpTestTenant.CreateAdminAsync(root, _auth, a, _ct);
        using var second = await HttpTestTenant.CreateAdminAsync(root, _auth, b, _ct);
        var title = $"Shared-{Guid.NewGuid():N}";
        var own = await CreateAsync(first, title);
        var other = await CreateAsync(second, title);
        own.ShouldNotBe(other);
        (await SearchAsync(first, $"?search={title}&tenant={b}&tenantId={b}", 1)).Single().GetProperty("id").GetGuid().ShouldBe(own);
        (await SearchAsync(second, $"?search={title}&tenant={a}&tenantId={a}", 1)).Single().GetProperty("id").GetGuid().ShouldBe(other);
    }

    private async Task<Guid> CreateAsync(HttpClient client, string title, string? category = null)
    {
        using var response = await client.PostAsJsonAsync(Tickets, new { title, category, priority = "Medium" }, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<Guid>(_ct);
    }

    private async Task<JsonElement[]> SearchAsync(HttpClient client, string query, int expected)
    {
        using var response = await client.GetAsync(Tickets + query, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/json");
        response.Headers.GetValues("api-supported-versions").Single().ShouldBe("1");
        var page = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
        page.GetProperty("pageNumber").GetInt32().ShouldBe(1);
        page.GetProperty("pageSize").GetInt32().ShouldBe(20);
        page.GetProperty("totalCount").GetInt64().ShouldBe((long)expected);
        page.GetProperty("totalPages").GetInt32().ShouldBe(expected == 0 ? 0 : 1);
        page.GetProperty("hasPrevious").GetBoolean().ShouldBeFalse();
        page.GetProperty("hasNext").GetBoolean().ShouldBeFalse();
        return page.GetProperty("items").EnumerateArray().ToArray();
    }
}
