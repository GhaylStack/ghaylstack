using Integration.Tests.Infrastructure;
using Integration.Tests.Infrastructure.Extensions;

namespace Integration.Tests.Tests.Users;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class UserManagementTests
{
    private readonly GhaylWebApplicationFactory _factory;
    private readonly AuthHelper _auth;

    public UserManagementTests(GhaylWebApplicationFactory factory)
    {
        _factory = factory;
        _auth = new AuthHelper(factory);
    }

    [Fact]
    public async Task GetProfile_Should_ReturnCurrentUser_When_Authenticated()
    {
        using var client = await _auth.CreateRootAdminClientAsync();

        var response = await client.GetAsync($"{TestConstants.IdentityBasePath}/profile");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await response.DeserializeAsync<UserDto>();
        user.Email.ShouldBe(TestConstants.RootAdminEmail, StringCompareShould.IgnoreCase);
    }

    [Fact]
    public async Task GetProfile_Should_Return401_When_NotAuthenticated()
    {
        using var client = _factory.CreateClient();
        client.DefaultRequestHeaders.Add("tenant", TestConstants.RootTenantId);

        var response = await client.GetAsync($"{TestConstants.IdentityBasePath}/profile");

        response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task GetUsers_Should_ReturnPagedList_When_Authenticated()
    {
        using var client = await _auth.CreateRootAdminClientAsync();

        var response = await client.GetAsync($"{TestConstants.IdentityBasePath}/users?pageNumber=1&pageSize=10");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GetUserById_Should_ReturnMatchingUser_When_UserExists()
    {
        using var client = await _auth.CreateRootAdminClientAsync();
        var uniqueId = Guid.NewGuid().ToString("N")[..8];

        // Create a user
        var registerResponse = await client.PostAsJsonAsync($"{TestConstants.IdentityBasePath}/register", new
        {
            firstName = "GetById",
            lastName = "Test",
            email = $"getbyid-{uniqueId}@example.com",
            userName = $"getbyid-{uniqueId}",
            password = "Test@1234!",
            confirmPassword = "Test@1234!"
        });
        registerResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var registered = await registerResponse.DeserializeAsync<RegisterResult>();

        // Retrieve the user by ID
        var response = await client.GetAsync($"{TestConstants.IdentityBasePath}/users/{registered.UserId}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var user = await response.DeserializeAsync<UserDto>();
        user.FirstName.ShouldBe("GetById");
        user.LastName.ShouldBe("Test");
    }

    [Fact]
    public async Task ToggleUserStatus_Should_ReturnNoContent_When_DeactivatingUser()
    {
        using var client = await _auth.CreateRootAdminClientAsync();
        var uniqueId = Guid.NewGuid().ToString("N")[..8];

        var registerResponse = await client.PostAsJsonAsync($"{TestConstants.IdentityBasePath}/register", new
        {
            firstName = "Toggle",
            lastName = "Status",
            email = $"toggle-{uniqueId}@example.com",
            userName = $"toggle-{uniqueId}",
            password = "Test@1234!",
            confirmPassword = "Test@1234!"
        });
        registerResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var registered = await registerResponse.DeserializeAsync<RegisterResult>();

        // PATCH /users/{id} toggles status
        var request = new HttpRequestMessage(HttpMethod.Patch, $"{TestConstants.IdentityBasePath}/users/{registered.UserId}")
        {
            Content = JsonContent.Create(new { isActive = false })
        };

        var response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task RouteIsAuthoritativeForAccountStatusAndConflictingTargetsCannotWrite()
    {
        using var client = await _auth.CreateRootAdminClientAsync();
        var name = $"target-{Guid.NewGuid():N}";
        var password = $"A!7{Guid.NewGuid():N}b";
        var users = $"{TestConstants.IdentityBasePath}/users";
        async Task<string> CreateAsync(string suffix)
        {
            using var created = await client.PostAsJsonAsync($"{TestConstants.IdentityBasePath}/register", new
            {
                firstName = "Route",
                lastName = "Test",
                email = $"{name}{suffix}@example.com",
                userName = name + suffix,
                password,
                confirmPassword = password
            });
            created.StatusCode.ShouldBe(HttpStatusCode.Created);
            return (await created.DeserializeAsync<RegisterResult>()).UserId;
        }

        async Task<bool> ReadAsync(string id)
        {
            using var response = await client.GetAsync($"{users}/{id}");
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            return (await response.DeserializeAsync<UserDto>()).IsActive;
        }

        var first = await CreateAsync("a");
        var other = await CreateAsync("b");
        var route = $"{users}/{first}";
        var previous = await ReadAsync(first);
        var neighbor = await ReadAsync(other);
        using var mismatch = await client.PatchAsJsonAsync(route, new { userId = other, activateUser = !previous });
        mismatch.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await ReadAsync(first)).ShouldBe(previous);
        (await ReadAsync(other)).ShouldBe(neighbor);

        using var implicitTarget = await client.PatchAsJsonAsync(route, new { userId = "  ", activateUser = !previous });
        implicitTarget.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await ReadAsync(first)).ShouldBe(!previous);
        using var explicitTarget = await client.PatchAsJsonAsync(route, new { userId = first, activateUser = previous });
        explicitTarget.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await ReadAsync(first)).ShouldBe(previous);
        (await ReadAsync(other)).ShouldBe(neighbor);
    }

    [Fact]
    public async Task DeleteUser_Should_ReturnNoContent_When_UserExists()
    {
        using var client = await _auth.CreateRootAdminClientAsync();
        var uniqueId = Guid.NewGuid().ToString("N")[..8];

        var registerResponse = await client.PostAsJsonAsync($"{TestConstants.IdentityBasePath}/register", new
        {
            firstName = "Delete",
            lastName = "Test",
            email = $"delete-{uniqueId}@example.com",
            userName = $"delete-{uniqueId}",
            password = "Test@1234!",
            confirmPassword = "Test@1234!"
        });
        registerResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var registered = await registerResponse.DeserializeAsync<RegisterResult>();

        var response = await client.DeleteAsync($"{TestConstants.IdentityBasePath}/users/{registered.UserId}");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }
}
