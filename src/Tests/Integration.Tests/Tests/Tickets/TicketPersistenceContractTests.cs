using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Tickets.Data;
using Integration.Tests.Infrastructure;
using Comment = GhaylStack.Modules.Tickets.Contracts.Dtos.TicketCommentDto;
using Permissions = GhaylStack.Modules.Tickets.Contracts.Authorization.TicketsPermissions.Tickets;
using Summary = GhaylStack.Modules.Tickets.Contracts.Dtos.TicketDto;

namespace Integration.Tests.Tests.Tickets;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class TicketPersistenceContractTests(GhaylWebApplicationFactory factory)
{
    private const string Tickets = TestConstants.TicketsBasePath + "/tickets";
    private readonly AuthHelper _auth = new(factory);
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Concurrent_submissions_reserve_deleted_numbers_only_in_their_own_tenant()
    {
        using var root = await _auth.CreateRootAdminClientAsync(_ct);
        await PostIdAsync(root, Tickets, new { title = "Independent numbering" });
        var key = $"tk{Guid.NewGuid():N}"[..14];
        using var tenant = await HttpTestTenant.CreateAdminAsync(root, _auth, key, _ct);
        var first = await PostIdAsync(tenant, Tickets, new { title = "Original" });
        var path = $"{Tickets}/{first}";
        var thread = path + "/comments";
        var comment = await PostIdAsync(tenant, thread, new { body = "  Retain this reply  " });
        (await ReadAsync<Summary>(tenant, path)).Number.ShouldBe("TK-1");

        await AssertHiddenAsync(root, path);
        using var deletion = await tenant.DeleteAsync(path, _ct);
        deletion.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        await AssertHiddenAsync(tenant, path);

        var competing = await Task.WhenAll(
            PostIdAsync(tenant, Tickets, new { title = "North" }),
            PostIdAsync(tenant, Tickets, new { title = "South" }),
            PostIdAsync(tenant, Tickets, new { title = "West" }));
        var tickets = await Task.WhenAll(competing.Select(id => ReadAsync<Summary>(tenant, $"{Tickets}/{id}")));
        tickets.Select(t => t.Number).Order(StringComparer.Ordinal).ShouldBe(new[] { "TK-2", "TK-3", "TK-4" });

        using var restored = await tenant.PostAsync(path + "/restore", null, _ct);
        restored.StatusCode.ShouldBe(HttpStatusCode.OK);
        var original = await ReadAsync<Summary>(tenant, path);
        original.Number.ShouldBe("TK-1");
        original.CommentCount.ShouldBe(1);
        var reply = (await ReadAsync<Comment[]>(tenant, thread)).Single();
        reply.Id.ShouldBe(comment);
        reply.Body.ShouldBe("Retain this reply");
        reply.TicketId.ShouldBe(first);
        reply.AuthorUserId.ShouldBe(original.ReporterUserId);
    }

    [Fact]
    public async Task Equal_comment_times_use_ascending_identity_and_search_counts_only_live_replies_per_ticket()
    {
        using var admin = await _auth.CreateRootAdminClientAsync(_ct);
        var marker = Guid.NewGuid().ToString("N");
        var request = new { title = "Identical subject", description = $"Log MIXED{marker} entry" };
        var first = await PostIdAsync(admin, Tickets, request);
        var second = await PostIdAsync(admin, Tickets, request);
        var thread = $"{Tickets}/{first}/comments";
        var a = await PostIdAsync(admin, thread, new { body = "a" });
        var b = await PostIdAsync(admin, thread, new { body = "b" });
        var early = await PostIdAsync(admin, thread, new { body = "earlier" });
        var removed = await PostIdAsync(admin, thread, new { body = "removed" });
        await ArrangeCommentTimesAsync(first, early, removed);

        var replies = await ReadAsync<Comment[]>(admin, thread);
        replies.Select(c => c.Id).ShouldBe(new[] { a, b }.Order().Prepend(early));
        replies[0].CreatedAtUtc.ShouldBeLessThan(replies[1].CreatedAtUtc);
        replies[1].CreatedAtUtc.ShouldBe(replies[2].CreatedAtUtc);
        replies.All(c => c.TicketId == first).ShouldBeTrue();

        var query = $"{Tickets}?search=%20mixed{marker}%20&sortBy=tItLe&sortDir=desc";
        var page = await ReadAsync<PagedResponse<Summary>>(admin, query);
        page.TotalCount.ShouldBe(2L);
        page.Items.Select(item => item.Id).ShouldBe(new[] { first, second }.Order());
        page.Items.Single(item => item.Id == first).CommentCount.ShouldBe(3);
        page.Items.Single(item => item.Id == second).CommentCount.ShouldBe(0);

        var distant = await ReadAsync<PagedResponse<Summary>>(admin, query + "&pageNumber=2147483647&pageSize=200");
        distant.Items.ShouldBeEmpty();
        distant.PageNumber.ShouldBe(int.MaxValue);
        distant.PageSize.ShouldBe(200);
        distant.TotalCount.ShouldBe(2L);
        distant.TotalPages.ShouldBe(1);
        distant.HasPrevious.ShouldBeTrue();
        distant.HasNext.ShouldBeFalse();
    }

    [Fact]
    public async Task Scoped_tickets_hide_the_thread_and_reject_deletion_outside_the_unit_and_keep_targets_after_restore()
    {
        using var admin = await _auth.CreateRootAdminClientAsync(_ct);
        var unitId = await OrganizationScenario.UnitAsync(admin, await OrganizationScenario.TypeAsync(admin));
        var category = Guid.NewGuid().ToString("N");
        var policy = await PostIdAsync(admin, Tickets + "/sla/policies", new
        {
            category, unitId, name = "Response window", priority = "Medium", active = true, expectedVersion = 0,
            firstResponseMinutes = 15, resolutionMinutes = 60, escalate = false
        });
        var title = $"Scoped {Guid.NewGuid():N}";
        using var denied = await admin.PostAsJsonAsync(Tickets, new
        {
            title, category, priority = "Medium", assignedToUserId = Guid.NewGuid()
        }, _ct);
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var id = await PostIdAsync(admin, Tickets, new { title, category, priority = "Medium" });
        var path = $"{Tickets}/{id}";
        var note = await PostIdAsync(admin, path + "/comments", new { body = "Scoped reply" });
        var (_, email) = await new OrganizationScenario(factory).CreateUserAsync(admin, Permissions.View, Permissions.Delete);
        using var outsider = await _auth.CreateAuthenticatedClientAsync(email, TestConstants.DefaultPassword, ct: _ct);
        await AssertHiddenAsync(outsider, path);

        var query = $"{Tickets}?search={Uri.EscapeDataString(title)}";
        (await ReadAsync<PagedResponse<Summary>>(outsider, query)).TotalCount.ShouldBe(0L);
        using var deleted = await admin.DeleteAsync(path, _ct);
        deleted.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await ReadAsync<PagedResponse<Summary>>(admin, query)).TotalCount.ShouldBe(0L);
        using var restored = await admin.PostAsync(path + "/restore", null, _ct);
        restored.StatusCode.ShouldBe(HttpStatusCode.OK);

        var row = (await ReadAsync<PagedResponse<Summary>>(admin, query)).Items.Single();
        row.Id.ShouldBe(id);
        row.CommentCount.ShouldBe(1);
        (await ReadAsync<Comment[]>(admin, path + "/comments")).Single().Id.ShouldBe(note);
        var sla = Assert.IsType<GhaylStack.Modules.Tickets.Contracts.Dtos.TicketSlaDto>(row.Sla);
        sla.PolicyId.ShouldBe(policy);
        sla.UnitId.ShouldBe(unitId);
        sla.Version.ShouldBe(1);
        sla.Targets.Single(t => t.Kind == "FirstResponse").DueAtUtc.ShouldBe(row.CreatedAtUtc.AddMinutes(15));
        sla.Targets.Single(t => t.Kind == "Resolution").DueAtUtc.ShouldBe(row.CreatedAtUtc.AddHours(1));
    }

    private async Task ArrangeCommentTimesAsync(Guid ticket, Guid early, Guid removed)
    {
        // PostgreSQL can store equal timestamps. Give the last surviving reply the earliest time.
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var tenant = await services.GetRequiredService<IMultiTenantStore<AppTenantInfo>>().GetAsync(TestConstants.RootTenantId);
        services.GetRequiredService<IMultiTenantContextSetter>().MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
        var db = services.GetRequiredService<TicketsDbContext>();
        var comments = await db.TicketComments.AsTracking().Where(c => c.TicketId == ticket).ToListAsync(_ct);
        var tied = comments.Max(c => c.CreatedAtUtc);
        foreach (var item in comments)
        {
            db.Entry(item).Property(c => c.CreatedAtUtc).CurrentValue = item.Id == early ? tied.AddSeconds(-1) : tied;
        }
        db.TicketComments.Remove(comments.Single(c => c.Id == removed));
        await db.SaveChangesAsync(_ct);
    }

    private async Task AssertHiddenAsync(HttpClient client, string path)
    {
        using var comments = await client.GetAsync(path + "/comments", _ct);
        comments.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var deletion = await client.DeleteAsync(path, _ct);
        deletion.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    private async Task<Guid> PostIdAsync(HttpClient client, string path, object payload)
    {
        using var response = await client.PostAsJsonAsync(path, payload, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<Guid>(_ct);
    }

    private async Task<T> ReadAsync<T>(HttpClient client, string path) where T : class =>
        await client.GetFromJsonAsync<T>(path, _ct) ?? throw new InvalidOperationException("Expected a response body.");
}
