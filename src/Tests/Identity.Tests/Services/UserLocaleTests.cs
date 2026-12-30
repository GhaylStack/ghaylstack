using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Identity.Tests.Services;

/// <summary>
/// Covers the User.Locale foundation: UpdateAsync persists the locale onto the entity and
/// GetAsync projects it back onto the DTO.
/// </summary>
public sealed class UserLocaleTests : IAsyncLifetime
{
    private readonly ScopedAccountStore _accounts = new("root");
    public ValueTask InitializeAsync() => _accounts.InitializeAsync();
    public async ValueTask DisposeAsync()
    {
        try
        {
            _userManager.Dispose();
        }
        finally
        {
            await _accounts.DisposeAsync();
        }
    }

    private readonly UserManager<GhaylUser> _userManager;
    private readonly SignInManager<GhaylUser> _signInManager;
    private readonly IStorageService _storageService;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenantAccessor;

    public UserLocaleTests()
    {
        _userManager = Substitute.For<UserManager<GhaylUser>>(
            Substitute.For<IUserStore<GhaylUser>>(), null, null, null, null, null, null, null, null);
        _signInManager = Substitute.For<SignInManager<GhaylUser>>(
            _userManager,
            Substitute.For<IHttpContextAccessor>(),
            Substitute.For<IUserClaimsPrincipalFactory<GhaylUser>>(),
            Options.Create(new IdentityOptions()),
            Substitute.For<ILogger<SignInManager<GhaylUser>>>(),
            Substitute.For<IAuthenticationSchemeProvider>(),
            Substitute.For<IUserConfirmation<GhaylUser>>());
        _signInManager.RefreshSignInAsync(Arg.Any<GhaylUser>()).Returns(Task.CompletedTask);
        _storageService = Substitute.For<IStorageService>();
        _tenantAccessor = _accounts.Selection;
    }

    private UserProfileService CreateSut() =>
        new(_userManager, _signInManager, _storageService, _tenantAccessor,
            Substitute.For<IRequestContextService>(), new IdentityErrorDescriber());

    [Fact]
    public async Task UpdateAsync_persists_the_supplied_locale_onto_the_user()
    {
        // Arrange
        var user = new GhaylUser { Id = "u1", Email = "u@example.test", UserName = "u" };
        await _accounts.BindAsync(_userManager, user);
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);
        var sut = CreateSut();

        // Act
        await sut.UpdateAsync("u1", "First", "Last", string.Empty, null!, false, "pt-BR", null, CancellationToken.None);

        // Assert
        user.Locale.ShouldBe("pt-BR");
    }

    [Fact]
    public async Task UpdateAsync_with_null_locale_preserves_the_existing_value()
    {
        // Arrange — a text-only edit forwards a null locale; the user already chose en-US.
        var user = new GhaylUser { Id = "u1", Email = "u@example.test", UserName = "u", Locale = "en-US" };
        await _accounts.BindAsync(_userManager, user);
        _userManager.UpdateAsync(user).Returns(IdentityResult.Success);
        var sut = CreateSut();

        // Act
        await sut.UpdateAsync("u1", "First", "Last", string.Empty, null!, false, null, null, CancellationToken.None);

        // Assert
        user.Locale.ShouldBe("en-US");
    }

    [Fact]
    public async Task GetAsync_projects_the_persisted_locale_onto_the_dto()
    {
        // Arrange
        var user = new GhaylUser { Id = "u1", Email = "u@example.test", UserName = "u", Locale = "pt-BR" };
        await _accounts.BindAsync(_userManager, user);
        var sut = CreateSut();

        // Act
        var dto = await sut.GetAsync("u1", CancellationToken.None);

        // Assert
        dto.Locale.ShouldBe("pt-BR");
    }
}
