using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Domain;
using Integration.Tests.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using static Integration.Tests.Tests.Impersonation.GrantStoreFixture;

namespace Integration.Tests.Tests.Impersonation;

[Collection(GrantStoreCollectionDefinition.Name)]
public sealed partial class PostgreSqlImpersonationTests(GrantStoreFixture stores) : IClassFixture<GrantStoreFixture>
{
    private const string Profile = TestConstants.IdentityBasePath + "/profile";
    private const string Impersonate = TestConstants.IdentityBasePath + "/impersonation";
    private const string End = Impersonate + "/end";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly string _actor = Guid.NewGuid().ToString("D");

    [Theory]
    [InlineData(Shared, Root)]
    [InlineData(Dedicated, Root)]
    [InlineData(Dedicated, Dedicated)]
    public async Task ReturnClosesTheSharedGrantAndBindsOnlyTheHomeSession(string targetTenant, string selected)
    {
        var attempt = await StartAsync(targetTenant, selected);
        using var client = Client(stores.Peer, attempt.Access, targetTenant);
        using var response = await client.PostAsync(End, null, _ct);
        var restored = await VerifyReturnAsync(attempt, response);

        using var wrongStore = await RefreshAsync(restored, targetTenant);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongStore.StatusCode);
        using var rotated = await RefreshAsync(restored, Root);
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var next = await rotated.Content.ReadFromJsonAsync<TokenRefreshResult>(_ct);
        Assert.NotNull(next);
        Assert.True(next.RefreshToken != restored.RefreshToken);
        Assert.Equal(SessionId(restored.AccessToken), SessionId(next.Token));
        await AssertProfileAsync(stores.Peer, next.Token, Root, RoleConstants.Admin);
        using var replay = await RefreshAsync(restored, Root);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        await AssertNoTargetCredentialsAsync(attempt);
    }

    [Fact]
    public async Task AGrantWithTheSameTokenIdentifierInAnotherDatabaseIsUntouchedByEnd()
    {
        var attempt = await StartAsync(Dedicated, Root);
        var otherId = await AddLocalGrantAsync(attempt, Guid.NewGuid().ToString("D"));
        using var client = Client(stores.Peer, attempt.Access, Dedicated);
        using var response = await client.PostAsync(End, null, _ct);
        await VerifyReturnAsync(attempt, response);
        var other = await ReadAsync(Dedicated, otherId);
        Assert.False(other.IsTerminal);
        Assert.NotEqual(_actor, other.ActorUserId);
    }

    [Fact]
    public async Task AFailedCloseRollsBackWithoutIssuingAnOperatorSessionOrChangingTheRefreshCredential()
    {
        var attempt = await StartAsync(Dedicated, Root);
        stores.RejectCommit(attempt.Grant.Id);
        using var client = Client(stores.Peer, attempt.Access, Dedicated);
        using var response = await client.PostAsync(End, null, _ct);
        Assert.True(stores.WasRejected(attempt.Grant.Id));
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.False((await ReadAsync(Root, attempt.Grant.Id)).IsTerminal);
        Assert.Equal(0, stores.EndCount(_actor));
        Assert.Equal(SessionId(attempt.Operator.AccessToken), Assert.Single(await HomeSessionsAsync()));
        await AssertNoTargetCredentialsAsync(attempt);
        await AssertProfileAsync(stores.Primary, attempt.Access, Dedicated, TargetRole);
        using var original = await RefreshAsync(attempt.Operator, Root);
        Assert.Equal(HttpStatusCode.OK, original.StatusCode);
    }

    [Fact]
    public async Task MissingHomeActorClosesTheGrantEvenWhenTheDedicatedAccountHasTheSameId()
    {
        var attempt = await StartAsync(Dedicated, Dedicated);
        Assert.Equal(1, await stores.WithDatabaseAsync(Root, db =>
            db.Users.Where(user => user.Id == _actor).ExecuteDeleteAsync(_ct), _ct));

        using var client = Client(stores.Peer, attempt.Access, Dedicated);
        using var response = await client.PostAsync(End, null, _ct);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, stores.EndCount(_actor));
        Assert.Empty(await HomeSessionsAsync());
        await AssertNoTargetCredentialsAsync(attempt);
        await AssertClosedAsync(attempt);
    }

    private sealed class Attempt(TokenResult initial, string access, ClaimsPrincipal principal, ImpersonationGrant grant)
    {
        internal TokenResult Operator => initial;
        internal string Access => access;
        internal ClaimsPrincipal Principal => principal;
        internal ImpersonationGrant Grant => grant;
        internal string Tenant => grant.ImpersonatedTenantId;
        internal string Subject => grant.ImpersonatedUserId;
    }

    private async Task<Attempt> StartAsync(string tenant, string selected)
    {
        // Deliberately collide only across physical stores. The shared Users primary key is global.
        string target = tenant == Dedicated ? _actor : Guid.NewGuid().ToString("D");
        var initial = await stores.CreateAccountsAsync(_actor, target, tenant, _ct);
        if (selected == Dedicated)
        {
            // Prove the support selection actually resolved before relying on it in the start request.
            await AssertProfileAsync(stores.Primary, initial.AccessToken, Dedicated, TargetRole);
        }

        using var client = Client(stores.Primary, initial.AccessToken, selected);
        using var response = await client.PostAsJsonAsync(Impersonate + "/start", new
        {
            targetUserId = target, targetTenantId = tenant, reason = "Store isolation check", durationMinutes = 10
        }, _ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var issued = await response.Content.ReadFromJsonAsync<ImpersonationResponse>(_ct);
        Assert.NotNull(issued);
        var principal = await AuthenticateAsync(issued.AccessToken);
        Assert.Equal(target, principal.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.Equal(_actor, principal.FindFirstValue(ClaimConstants.ActorSubject));
        Assert.Equal(Root, principal.FindFirstValue(ClaimConstants.ActorTenant));
        Assert.Equal(tenant, principal.FindFirstValue(ClaimConstants.Tenant));
        Assert.Equal(TargetRole, Assert.Single(principal.FindAll(ClaimTypes.Role)).Value);
        Assert.Null(principal.FindFirst(ClaimConstants.SessionId));
        Assert.Null(principal.FindFirst("locale"));

        var grant = await stores.WithDatabaseAsync(Root, db => db.ImpersonationGrants.AsNoTracking()
            .SingleAsync(row => row.ActorUserId == _actor, _ct), _ct);
        Assert.True(grant.Jti == principal.FindFirstValue(JwtRegisteredClaimNames.Jti));
        Assert.Equal((Root, tenant, target), (grant.ActorTenantId, grant.ImpersonatedTenantId, grant.ImpersonatedUserId));
        Assert.False(grant.IsTerminal);
        Assert.Equal(issued.AccessTokenExpiresAt.Ticks / TimeSpan.TicksPerMicrosecond,
            grant.ExpiresAtUtc.Ticks / TimeSpan.TicksPerMicrosecond);
        Assert.False(await stores.WithDatabaseAsync(Dedicated, db =>
            db.ImpersonationGrants.AnyAsync(row => row.Jti == grant.Jti, _ct), _ct));

        var attempt = new Attempt(initial, issued.AccessToken, principal, grant);
        Assert.Equal(SessionId(initial.AccessToken), Assert.Single(await HomeSessionsAsync()));
        await AssertNoTargetCredentialsAsync(attempt);
        Assert.True(await AllowedInTargetScopeAsync(attempt));
        await AssertProfileAsync(stores.Primary, attempt.Access, tenant, TargetRole);
        await AssertProfileAsync(stores.Peer, attempt.Access, tenant, TargetRole);
        return attempt;
    }

    private async Task<TokenResult> VerifyReturnAsync(Attempt attempt, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var restored = await response.Content.ReadFromJsonAsync<TokenResult>(_ct);
        Assert.NotNull(restored);
        Assert.False(string.IsNullOrWhiteSpace(restored.RefreshToken));
        var principal = await AuthenticateAsync(restored.AccessToken);
        Assert.Equal(_actor, principal.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.Equal(Root, principal.FindFirstValue(ClaimConstants.Tenant));
        Assert.Equal(RoleConstants.Admin, Assert.Single(principal.FindAll(ClaimTypes.Role)).Value);
        Assert.Null(principal.FindFirst(ClaimConstants.ActorSubject));
        Assert.Null(principal.FindFirst(ClaimConstants.ActorTenant));
        var original = SessionId(attempt.Operator.AccessToken);
        var replacement = SessionId(restored.AccessToken);
        Assert.NotEqual(original, replacement);
        var rows = await HomeSessionsAsync();
        Assert.Equal(2, rows.Length);
        Assert.Contains(original, rows);
        Assert.Contains(replacement, rows);
        Assert.Equal(1, stores.EndCount(_actor));
        await AssertNoTargetCredentialsAsync(attempt);
        await AssertClosedAsync(attempt);
        await AssertProfileAsync(stores.Primary, restored.AccessToken, Root, RoleConstants.Admin);
        return restored;
    }

    private async Task AssertClosedAsync(Attempt attempt)
    {
        var grant = await ReadAsync(Root, attempt.Grant.Id);
        Assert.NotNull(grant.EndedAtUtc);
        Assert.Null(grant.RevokedAtUtc);
        Assert.False(await AllowedInTargetScopeAsync(attempt));
        await AssertDeniedAsync(stores.Primary, attempt);
        await AssertDeniedAsync(stores.Peer, attempt);
    }

    private async Task AssertNoTargetCredentialsAsync(Attempt attempt)
    {
        bool untouched = await stores.WithDatabaseAsync(attempt.Tenant, async db =>
            await db.Users.AnyAsync(u => u.Id == attempt.Subject && u.RefreshToken == null, _ct)
            && !await db.UserSessions.AnyAsync(s => s.UserId == attempt.Subject, _ct), _ct);
        Assert.True(untouched);
    }

    private Task<Guid[]> HomeSessionsAsync() => stores.WithDatabaseAsync(Root, db => db.UserSessions
        .Where(s => s.UserId == _actor).Select(s => s.Id).ToArrayAsync(_ct), _ct);

    private Task<ImpersonationGrant> ReadAsync(string tenant, Guid id) => stores.WithDatabaseAsync(tenant,
        db => db.ImpersonationGrants.AsNoTracking().SingleAsync(row => row.Id == id, _ct), _ct);

    private Task<Guid> AddLocalGrantAsync(Attempt attempt, string actor) =>
        stores.WithDatabaseAsync(Dedicated, async db =>
        {
            var grant = attempt.Grant;
            var local = ImpersonationGrant.Create(Guid.NewGuid(), grant.Jti, actor, null, Root, attempt.Subject,
                null, Dedicated, "Independent row", grant.StartedAtUtc, grant.ExpiresAtUtc);
            db.ImpersonationGrants.Add(local);
            await db.SaveChangesAsync(_ct);
            return local.Id;
        }, _ct);

    private async Task<ClaimsPrincipal> AuthenticateAsync(string access)
    {
        await using var scope = stores.Primary.Services.CreateAsyncScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider, RequestAborted = _ct };
        http.Request.Headers.Authorization = "Bearer " + access;
        var auth = await http.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
        Assert.True(auth.Succeeded);
        Assert.NotNull(auth.Principal);
        return auth.Principal;
    }

    // Re-evaluate the same principal as the hub invocation filter, after tenant selection.
    private Task<bool> AllowedInTargetScopeAsync(Attempt attempt) => stores.WithTenantAsync(attempt.Tenant,
        provider => SessionAccess.IsAllowedAsync(attempt.Principal, provider, _ct), _ct);

    private static Guid SessionId(string access)
    {
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(access);
        return Guid.ParseExact(jwt.Claims.Single(c => c.Type == ClaimConstants.SessionId).Value, "D");
    }

    private static HttpClient Client(WebApplicationFactory<Program> host, string access, string tenant)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access);
        client.DefaultRequestHeaders.Add("tenant", tenant);
        return client;
    }

    private async Task AssertProfileAsync(WebApplicationFactory<Program> host, string access, string tenant, string firstName)
    {
        using var client = Client(host, access, tenant);
        using var response = await client.GetAsync(Profile, _ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = await response.Content.ReadFromJsonAsync<UserDto>(_ct);
        Assert.Equal(firstName, user?.FirstName);
    }

    private async Task AssertDeniedAsync(WebApplicationFactory<Program> host, Attempt attempt)
    {
        using var client = Client(host, attempt.Access, attempt.Tenant);
        using var profile = await client.GetAsync(Profile, _ct);
        Assert.Equal(HttpStatusCode.Unauthorized, profile.StatusCode);
        using var replay = await client.PostAsync(End, null, _ct);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
    }

    private async Task<HttpResponseMessage> RefreshAsync(TokenResult issued, string tenant)
    {
        using var client = stores.Primary.CreateClient();
        client.DefaultRequestHeaders.Add("tenant", tenant);
        return await client.PostAsJsonAsync(TestConstants.IdentityBasePath + "/token/refresh",
            new { token = issued.AccessToken, issued.RefreshToken }, _ct);
    }
}
