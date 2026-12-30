using System.Text.Json;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Data;
using Integration.Tests.Infrastructure;

namespace Integration.Tests.Tests.Sessions;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class AdminRevokeAllHttpTests(GhaylWebApplicationFactory factory)
{
    private const string Identity = TestConstants.IdentityBasePath;
    private readonly AuthHelper _auth = new(factory);
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task Dashboard_empty_object_revokes_only_the_route_owner_after_denied_attempts()
    {
        using var admin = await _auth.CreateRootAdminClientAsync(_ct);
        var owner = await IdentityUserSeeder.CreateLoginableUserAsync(factory, admin, "browser-owner");
        var bystander = await IdentityUserSeeder.CreateLoginableUserAsync(factory, admin, "browser-other");
        using var first = await _auth.CreateAuthenticatedClientAsync(owner.Email, owner.Password, ct: _ct);
        using var second = await _auth.CreateAuthenticatedClientAsync(owner.Email, owner.Password, ct: _ct);
        using var basic = await _auth.CreateAuthenticatedClientAsync(bystander.Email, bystander.Password, ct: _ct);
        using var anonymous = factory.CreateClient();
        anonymous.DefaultRequestHeaders.Add("tenant", TestConstants.RootTenantId);
        var path = $"{Identity}/users/{owner.UserId}/sessions/revoke-all";
        foreach (var payload in new object[] { new { }, new { userId = bystander.UserId } })
        {
            using var challenge = await anonymous.PostAsJsonAsync(path, payload, _ct);
            challenge.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            using var forbidden = await basic.PostAsJsonAsync(path, payload, _ct);
            forbidden.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        }

        using var otherTenant = await HttpTestTenant.CreateAdminAsync(admin, _auth, $"session{Guid.NewGuid():N}"[..15], _ct);
        await AssertCountAsync(otherTenant, path, new { }, 0);
        await AssertProfileAsync(first, HttpStatusCode.OK);
        await AssertProfileAsync(second, HttpStatusCode.OK);
        await AssertProfileAsync(basic, HttpStatusCode.OK);

        await AssertCountAsync(admin, path, new { }, 2);
        await AssertCountAsync(admin, path, new { }, 0);
        await AssertProfileAsync(first, HttpStatusCode.Unauthorized);
        await AssertProfileAsync(second, HttpStatusCode.Unauthorized);
        await AssertProfileAsync(basic, HttpStatusCode.OK);
        await AssertProfileAsync(otherTenant, HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("reason")]
    [InlineData("empty")]
    [InlineData("matching")]
    public async Task Optional_body_identifier_preserves_the_route_and_original_reason(string shape)
    {
        using var admin = await _auth.CreateRootAdminClientAsync(_ct);
        var actor = await admin.GetFromJsonAsync<UserDto>(Identity + "/profile", _ct);
        var target = await IdentityUserSeeder.CreateLoginableUserAsync(factory, admin, "reason-owner");
        using var client = await _auth.CreateAuthenticatedClientAsync(target.Email, target.Password, ct: _ct);
        var path = $"{Identity}/users/{target.UserId}/sessions/revoke-all";
        const string reason = "Synthetic access review";
        object payload = shape switch
        {
            "reason" => new { reason },
            "empty" => new { reason, userId = Guid.Empty },
            "matching" => new { reason, userId = Guid.Parse(target.UserId) },
            _ => throw new ArgumentOutOfRangeException(nameof(shape))
        };
        await AssertCountAsync(admin, path, payload, 1);
        await AssertCountAsync(admin, path, new { reason = "Retry" }, 0);
        await AssertProfileAsync(client, HttpStatusCode.Unauthorized);

        using var scope = factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var tenant = await services.GetRequiredService<IMultiTenantStore<AppTenantInfo>>().GetAsync(TestConstants.RootTenantId);
        services.GetRequiredService<IMultiTenantContextSetter>().MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
        var session = await services.GetRequiredService<IdentityDbContext>().UserSessions.AsNoTracking()
            .Where(s => s.UserId == target.UserId).Select(s => new { s.IsRevoked, s.RevokedBy, s.RevokedReason }).SingleAsync(_ct);
        session.IsRevoked.ShouldBeTrue();
        session.RevokedBy.ShouldBe(actor!.Id);
        session.RevokedReason.ShouldBe(reason);
    }

    private async Task AssertCountAsync(HttpClient client, string path, object payload, int expected)
    {
        using var response = await client.PostAsJsonAsync(path, payload, _ct);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/json");
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(_ct);
        var member = body.EnumerateObject().Single();
        member.Name.ShouldBe("revokedCount");
        member.Value.GetInt32().ShouldBe(expected);
    }

    private async Task AssertProfileAsync(HttpClient client, HttpStatusCode status)
    {
        using var response = await client.GetAsync(Identity + "/profile", _ct);
        response.StatusCode.ShouldBe(status);
    }
}
