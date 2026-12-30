using System.Security.Claims;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Modules.Identity.Services;
using Shouldly;
using Xunit;

namespace Identity.Tests.Services;

public sealed class CurrentUserServiceTests
{
    private readonly CurrentUserService _current = new();

    [Fact]
    public void GetUserId_Should_ReturnGuid_When_Authenticated()
    {
        var original = Guid.NewGuid();
        _current.SetCurrentUser(CreateAuthenticatedPrincipal(original.ToString()));

        _current.GetUserId().ShouldBe(original);
    }

    [Fact]
    public void GetUserId_Should_ReturnStoredId_When_NotAuthenticated()
    {
        var stored = Guid.NewGuid();
        _current.SetCurrentUserId(stored.ToString());

        _current.GetUserId().ShouldBe(stored);
    }

    [Fact]
    public void GetUserId_Should_ReturnEmptyGuid_When_NoSource()
    {
        _current.GetUserId().ShouldBe(Guid.Empty);
    }

    [Fact]
    public void GetUserEmail_Should_ReturnEmail_When_Authenticated()
    {
        const string email = "test@example.com";
        _current.SetCurrentUser(CreateAuthenticatedPrincipal(Guid.NewGuid().ToString(), email: email));

        _current.GetUserEmail().ShouldBe(email);
    }

    [Fact]
    public void GetUserEmail_Should_ReturnEmpty_When_NotAuthenticated()
    {
        _current.SetCurrentUser(CreateUnauthenticatedPrincipal());

        _current.GetUserEmail().ShouldBe(string.Empty);
    }

    [Fact]
    public void IsAuthenticated_Should_ReturnTrue_When_UserAuthenticated()
    {
        _current.SetCurrentUser(CreateAuthenticatedPrincipal(Guid.NewGuid().ToString()));

        _current.IsAuthenticated().ShouldBeTrue();
    }

    [Fact]
    public void IsAuthenticated_Should_ReturnFalse_When_UserNotAuthenticated()
    {
        _current.SetCurrentUser(CreateUnauthenticatedPrincipal());

        _current.IsAuthenticated().ShouldBeFalse();
    }

    [Fact]
    public void IsAuthenticated_Should_ReturnFalse_When_NoPrincipalSet()
    {
        _current.IsAuthenticated().ShouldBeFalse();
    }

    [Fact]
    public void IsInRole_Should_ReturnTrue_When_UserHasRole()
    {
        var principal = CreateAuthenticatedPrincipal(Guid.NewGuid().ToString(), null, null, null, "Admin", "User");
        _current.SetCurrentUser(principal);

        _current.IsInRole("Admin").ShouldBeTrue();
    }

    [Fact]
    public void IsInRole_Should_ReturnFalse_When_UserLacksRole()
    {
        var principal = CreateAuthenticatedPrincipal(Guid.NewGuid().ToString(), null, null, null, "User");
        _current.SetCurrentUser(principal);

        _current.IsInRole("Admin").ShouldBeFalse();
    }

    [Fact]
    public void IsInRole_Should_ReturnFalse_When_NoPrincipal()
    {
        _current.IsInRole("Admin").ShouldBeFalse();
    }

    [Fact]
    public void GetUserClaims_Should_ReturnAllClaims_When_Authenticated()
    {
        const string email = "test@example.com";
        const string name = "Test User";
        _current.SetCurrentUser(CreateAuthenticatedPrincipal(Guid.NewGuid().ToString(), email, name));

        var claims = _current.GetUserClaims();

        claims.ShouldNotBeNull();
        claims.ShouldContain(claim => claim.Type == ClaimTypes.Email && claim.Value == email);
        claims.ShouldContain(claim => claim.Type == ClaimTypes.Name && claim.Value == name);
    }

    [Fact]
    public void GetUserClaims_Should_ReturnNull_When_NoPrincipal()
    {
        _current.GetUserClaims().ShouldBeNull();
    }

    [Fact]
    public void GetTenant_Should_ReturnTenant_When_Authenticated()
    {
        const string tenant = "tenant-1";
        _current.SetCurrentUser(CreateAuthenticatedPrincipal(Guid.NewGuid().ToString(), tenant: tenant));

        _current.GetTenant().ShouldBe(tenant);
    }

    [Fact]
    public void GetTenant_Should_ReturnEmpty_When_NotAuthenticated()
    {
        _current.SetCurrentUser(CreateUnauthenticatedPrincipal());

        _current.GetTenant().ShouldBe(string.Empty);
    }

    [Fact]
    public void SetCurrentUser_Should_Throw_When_CalledTwice()
    {
        var principal = CreateAuthenticatedPrincipal(Guid.NewGuid().ToString());
        _current.SetCurrentUser(principal);

        Should.Throw<CustomException>(() => _current.SetCurrentUser(principal));
    }

    [Fact]
    public void SetCurrentUser_Should_StorePrincipal()
    {
        var principal = CreateAuthenticatedPrincipal(Guid.NewGuid().ToString());

        _current.SetCurrentUser(principal);

        _current.IsAuthenticated().ShouldBeTrue();
    }

    [Fact]
    public void SetCurrentUserId_Should_Throw_When_CalledTwice()
    {
        var value = Guid.NewGuid().ToString();
        _current.SetCurrentUserId(value);

        Should.Throw<CustomException>(() => _current.SetCurrentUserId(value));
    }

    [Fact]
    public void SetCurrentUserId_Should_NotThrow_When_NullOrEmpty()
    {
        // Deliberately exercise a null argument at the non-nullable API boundary.
        Should.NotThrow(() => _current.SetCurrentUserId(null!));
        Should.NotThrow(() => _current.SetCurrentUserId(string.Empty));
    }

    [Fact]
    public void SetCurrentUserId_Should_ParseAndStoreGuid()
    {
        var identifier = Guid.NewGuid();

        _current.SetCurrentUserId(identifier.ToString());

        _current.GetUserId().ShouldBe(identifier);
    }

    [Fact]
    public void Name_Should_ReturnIdentityName_When_Set()
    {
        const string displayName = "John Doe";
        Claim[] entries =
        [
            new(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
            new(ClaimTypes.Name, displayName)
        ];
        var identity = new ClaimsIdentity(entries, "TestAuthType", ClaimTypes.Name, ClaimTypes.Role);
        _current.SetCurrentUser(new ClaimsPrincipal(identity));

        _current.Name.ShouldBe(displayName);
    }

    [Fact]
    public void Name_Should_ReturnNull_When_NoPrincipal()
    {
        _current.Name.ShouldBeNull();
    }

    private static ClaimsPrincipal CreateAuthenticatedPrincipal(
        string userId,
        string? email = null,
        string? name = null,
        string? tenant = null,
        params string[] roles)
    {
        var identity = new ClaimsIdentity("TestAuthType");
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, userId));
        AddOptionalClaim(ClaimTypes.Email, email);
        AddOptionalClaim(ClaimTypes.Name, name);
        AddOptionalClaim(CustomClaims.Tenant, tenant);

        foreach (var role in roles)
        {
            identity.AddClaim(new Claim(ClaimTypes.Role, role));
        }

        return new ClaimsPrincipal(identity);

        void AddOptionalClaim(string type, string? value)
        {
            if (value is not null)
            {
                identity.AddClaim(new Claim(type, value));
            }
        }
    }

    private static ClaimsPrincipal CreateUnauthenticatedPrincipal() => new(new ClaimsIdentity());
}
