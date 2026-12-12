using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Integration.Tests.Infrastructure;
using Integration.Tests.Tests.Sessions;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using System.Net.Http.Json;
using System.Net;
using Shouldly;
using Xunit;

namespace Integration.Tests.Tests.Authentication;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class RefreshTokenRevocationTests
{
    private readonly GhaylWebApplicationFactory _factory;
    private readonly AuthHelper _auth;

    public RefreshTokenRevocationTests(GhaylWebApplicationFactory factory)
    {
        _factory = factory;
        _auth = new AuthHelper(factory);
    }

    [Fact]
    public async Task RevokeSession_Should_InvalidateRefreshToken_When_SessionIsRevoked()
    {
        // Arrange - Login and get tokens
        var tokenPair = await _auth.GetRootAdminTokenAsync();
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("tenant", TestConstants.RootTenantId);
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokenPair.AccessToken);

        // Get current sessions
        var sessionsResponse = await client.GetAsync($"{TestConstants.IdentityBasePath}/sessions/me");
        var sessionsContent = await sessionsResponse.Content.ReadAsStringAsync();
        sessionsResponse.StatusCode.ShouldBe(HttpStatusCode.OK, $"Content: {sessionsContent}");
        var sessions = await sessionsResponse.Content.ReadFromJsonAsync<IEnumerable<UserSessionDto>>();
        var currentSession = sessions!.Single(s => s.IsCurrentSession);
        currentSession.ShouldNotBeNull();

        // Act - Revoke current session
        var revokeResponse = await client.DeleteAsync($"{TestConstants.IdentityBasePath}/sessions/{currentSession.Id}");
        revokeResponse.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await client.GetAsync($"{TestConstants.IdentityBasePath}/profile")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // Assert - Try to refresh token
        var refreshRequest = new HttpRequestMessage(HttpMethod.Post, $"{TestConstants.IdentityBasePath}/token/refresh");
        refreshRequest.Headers.Add("tenant", TestConstants.RootTenantId);
        refreshRequest.Content = JsonContent.Create(new
        {
            token = tokenPair.AccessToken,
            refreshToken = tokenPair.RefreshToken
        });

        var refreshResponse = await client.SendAsync(refreshRequest);

        // The refresh should fail because the session (and its refresh token) has been revoked
        refreshResponse.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Rotation_preserves_binding_and_revoke_others_spares_only_the_caller()
    {
        using var admin = await _auth.CreateRootAdminClientAsync();
        var user = await IdentityUserSeeder.CreateLoginableUserAsync(_factory, admin, "rotate-device");
        var first = await _auth.GetTokenAsync(user.Email, user.Password);
        var second = await _auth.GetTokenAsync(user.Email, user.Password);
        using var client = Client(second.AccessToken);
        var refresh = await client.PostAsJsonAsync($"{Base}/token/refresh",
            new { token = second.AccessToken, second.RefreshToken });
        refresh.StatusCode.ShouldBe(HttpStatusCode.OK);
        var rotated = await refresh.Content.ReadFromJsonAsync<TokenRefreshResult>();
        rotated.ShouldNotBeNull();
        var current = Binding(second.AccessToken);
        Binding(rotated.Token).ShouldBe(current);

        using var other = Client(first.AccessToken);
        using var renewed = Client(rotated.Token);
        (await other.GetAsync($"{Base}/profile")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var revoke = await other.PostAsJsonAsync($"{Base}/sessions/revoke-all",
            new { exceptSessionId = Binding(first.AccessToken) });
        revoke.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await other.GetAsync($"{Base}/profile")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync($"{Base}/profile")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await renewed.GetAsync($"{Base}/profile")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var denied = await renewed.PostAsJsonAsync($"{Base}/token/refresh", new { rotated.Token, rotated.RefreshToken });
        denied.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Legacy_refresh_upgrades_once_and_a_missing_bound_row_fails_closed()
    {
        using var admin = await _auth.CreateRootAdminClientAsync();
        var user = await IdentityUserSeeder.CreateLoginableUserAsync(_factory, admin, "legacy-session");
        var pair = await _auth.GetTokenAsync(user.Email, user.Password);
        var id = Binding(pair.AccessToken);
        await using var scope = _factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var tenant = await services.GetRequiredService<IMultiTenantStore<AppTenantInfo>>().GetAsync(TestConstants.RootTenantId);
        tenant.ShouldNotBeNull();
        services.GetRequiredService<IMultiTenantContextSetter>().MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
        var db = services.GetRequiredService<IdentityDbContext>();
        // A missing row must invalidate both modern credentials.
        (await db.UserSessions.Where(s => s.Id == id).ExecuteDeleteAsync()).ShouldBe(1);
        using var missing = Client(pair.AccessToken);
        (await missing.GetAsync($"{Base}/profile")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var noRow = await missing.PostAsJsonAsync($"{Base}/token/refresh", new { pair.RefreshToken });
        noRow.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // Model the older unprefixed credential and its exact persisted digest.
        var legacyRefresh = Convert.ToBase64String(Guid.NewGuid().ToByteArray());
        var digest = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(legacyRefresh)));
        (await db.Users.Where(u => u.Id == user.UserId).ExecuteUpdateAsync(set =>
            set.SetProperty(u => u.RefreshToken, digest))).ShouldBe(1);
        var legacy = Fixture(user.UserId, TestConstants.RootTenantId);
        using var client = Client(legacy);
        (await client.GetAsync($"{Base}/profile")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var body = new { token = legacy, refreshToken = legacyRefresh };
        var replies = await Task.WhenAll(client.PostAsJsonAsync($"{Base}/token/refresh", body),
            client.PostAsJsonAsync($"{Base}/token/refresh", body));
        var ok = replies.Single(r => r.StatusCode == HttpStatusCode.OK);
        replies.Single(r => r != ok).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var upgraded = await ok.Content.ReadFromJsonAsync<TokenRefreshResult>();
        upgraded.ShouldNotBeNull();
        var next = Binding(upgraded.Token);
        next.ShouldNotBe(id);
        using var active = Client(upgraded.Token);
        (await active.GetAsync($"{Base}/profile")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await active.DeleteAsync($"{Base}/sessions/{next}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await active.GetAsync($"{Base}/profile")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Bound_bearer_requires_valid_signature_one_binding_correct_owner_and_home_tenant()
    {
        var root = await _auth.GetRootAdminTokenAsync();
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(root.AccessToken);
        var subject = jwt.Subject;
        var binding = Binding(root.AccessToken).ToString("D");
        using var valid = Client(Fixture(subject, TestConstants.RootTenantId, binding));
        (await valid.GetAsync($"{Base}/profile")).StatusCode.ShouldBe(HttpStatusCode.OK);
        foreach (var token in new[]
        {
            Fixture(Guid.NewGuid().ToString(), TestConstants.RootTenantId, binding),
            Fixture(subject, "absent-tenant", binding),
            Fixture(subject, TestConstants.RootTenantId, "invalid"),
            Fixture(subject, TestConstants.RootTenantId, binding, binding),
            Fixture(subject, TestConstants.RootTenantId, Guid.NewGuid().ToString()),
            root.AccessToken[..(root.AccessToken.LastIndexOf('.') + 1)] + "AA",
        })
        {
            using var denied = Client(token);
            (await denied.GetAsync($"{Base}/profile")).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }
    }

    private const string Base = TestConstants.IdentityBasePath;

    private HttpClient Client(string token)
    {
        var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("tenant", TestConstants.RootTenantId);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static Guid Binding(string token) => Guid.Parse(new JwtSecurityTokenHandler().ReadJwtToken(token)
        .Claims.Single(c => c.Type == ClaimConstants.SessionId).Value);

    private static string Fixture(string subject, string tenant, params string[] bindings)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, subject),
            new(ClaimTypes.NameIdentifier, subject),
            new(ClaimConstants.Tenant, tenant),
        };
        claims.AddRange(bindings.Select(id => new Claim(ClaimConstants.SessionId, id)));
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestConstants.JwtSigningKey)),
            SecurityAlgorithms.HmacSha256);
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(TestConstants.JwtIssuer,
            TestConstants.JwtAudience, claims, expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: credentials));
    }
}
