using System.IdentityModel.Tokens.Jwt;
using Integration.Tests.Infrastructure;

namespace Integration.Tests.Tests.Authentication;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class TokenGenerationTests
{
    private readonly GhaylWebApplicationFactory _factory;
    private readonly AuthHelper _auth;

    public TokenGenerationTests(GhaylWebApplicationFactory factory)
    {
        _factory = factory;
        _auth = new AuthHelper(factory);
    }

    [Fact]
    public async Task GenerateToken_Should_ReturnAccessAndRefreshToken_When_CredentialsAreValid()
    {
        var token = await _auth.GetRootAdminTokenAsync();

        token.ShouldNotBeNull();
        token.AccessToken.ShouldNotBeNullOrWhiteSpace();
        token.RefreshToken.ShouldNotBeNullOrWhiteSpace();
        token.AccessTokenExpiresAt.ShouldBeGreaterThan(DateTime.UtcNow);
        token.RefreshTokenExpiresAt.ShouldBeGreaterThan(DateTime.UtcNow);
    }

    [Theory]
    [InlineData(null, "admin", HttpStatusCode.BadRequest)]
    [InlineData("admin", null, HttpStatusCode.OK)]
    [InlineData("ADMIN", "admin", HttpStatusCode.BadRequest)]
    [InlineData(null, "dashboard", HttpStatusCode.BadRequest)]
    [InlineData("dashboard", null, HttpStatusCode.Forbidden)]
    [InlineData("DASHBOARD", "dashboard", HttpStatusCode.BadRequest)]
    [InlineData("dashboard", "admin", HttpStatusCode.BadRequest)]
    [InlineData("admin", "dashboard", HttpStatusCode.BadRequest)]
    public async Task RootLogin_RejectsAlternateApplicationHeaders(string? modern, string? legacy, HttpStatusCode expected)
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("tenant", TestConstants.RootTenantId);
        if (modern is not null)
        {
            client.DefaultRequestHeaders.Add("X-Ghayl-App", modern);
        }

        if (legacy is not null)
        {
            client.DefaultRequestHeaders.Add("X-FSH-App", legacy);
        }

        using var response = await client.PostAsJsonAsync($"{TestConstants.IdentityBasePath}/token/issue", new
        {
            email = TestConstants.RootAdminEmail,
            password = TestConstants.DefaultPassword
        });
        response.StatusCode.ShouldBe(expected);
        if (expected == HttpStatusCode.OK)
        {
            var token = await response.Content.ReadFromJsonAsync<TokenResult>();
            token.ShouldNotBeNull();
            token.AccessToken.ShouldNotBeNullOrWhiteSpace();
            token.RefreshToken.ShouldNotBeNullOrWhiteSpace();
        }
        else
        {
            response.Content.Headers.ContentType?.MediaType.ShouldBe("application/problem+json");
        }
    }

    [Fact]
    public async Task GenerateToken_Should_Return401_When_PasswordIsIncorrect()
    {
        using var client = _factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Post, $"{TestConstants.IdentityBasePath}/token/issue");
        request.Headers.Add("tenant", TestConstants.RootTenantId);
        request.Content = JsonContent.Create(new
        {
            email = TestConstants.RootAdminEmail,
            password = "WrongPassword123!"
        });

        var response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("root", "root")]
    [InlineData("root", "")]
    [InlineData("", "root")]
    public async Task Login_rejects_multiple_tenant_fields_before_issuing_credentials(string first, string second)
    {
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{TestConstants.IdentityBasePath}/token/issue");
        request.Headers.Add("tenant", new[] { first, second });
        request.Content = JsonContent.Create(new
        {
            email = TestConstants.RootAdminEmail,
            password = TestConstants.DefaultPassword
        });

        using var result = await client.SendAsync(request, TestContext.Current.CancellationToken);
        result.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GenerateToken_Should_Return401_When_EmailDoesNotExist()
    {
        using var client = _factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Post, $"{TestConstants.IdentityBasePath}/token/issue");
        request.Headers.Add("tenant", TestConstants.RootTenantId);
        request.Content = JsonContent.Create(new
        {
            email = "nonexistent@example.com",
            password = TestConstants.DefaultPassword
        });

        var response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GenerateToken_Should_Return400_When_EmailIsEmpty()
    {
        using var client = _factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Post, $"{TestConstants.IdentityBasePath}/token/issue");
        request.Headers.Add("tenant", TestConstants.RootTenantId);
        request.Content = JsonContent.Create(new
        {
            email = "",
            password = TestConstants.DefaultPassword
        });

        var response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GenerateToken_Should_IncludeCorrectClaimsInJwt_When_LoginSucceeds()
    {
        var token = await _auth.GetRootAdminTokenAsync();

        var handler = new JwtSecurityTokenHandler();
        var jwt = handler.ReadJwtToken(token.AccessToken);

        jwt.Issuer.ShouldBe(TestConstants.JwtIssuer);
        jwt.Audiences.ShouldContain(TestConstants.JwtAudience);

        var emailClaim = jwt.Claims.FirstOrDefault(c =>
            c.Type is "email" or System.Security.Claims.ClaimTypes.Email);
        emailClaim.ShouldNotBeNull();
        emailClaim.Value.ShouldBe(TestConstants.RootAdminEmail, StringCompareShould.IgnoreCase);
    }

    [Fact]
    public async Task GenerateToken_Should_Fail_When_TenantHeaderIsMissing()
    {
        using var client = _factory.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Post, $"{TestConstants.IdentityBasePath}/token/issue");
        request.Content = JsonContent.Create(new
        {
            email = TestConstants.RootAdminEmail,
            password = TestConstants.DefaultPassword
        });

        var response = await client.SendAsync(request);

        response.IsSuccessStatusCode.ShouldBeFalse();
    }
}
