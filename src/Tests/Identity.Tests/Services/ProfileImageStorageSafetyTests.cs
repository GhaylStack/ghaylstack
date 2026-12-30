using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Identity.Tests.Services;

/// <summary>
/// The avatar field holds either an upload the profile service made or a URL the client set through
/// SetImageUrlAsync. "Delete current image" used to hand whatever was stored to the storage layer, so
/// a user could store <c>../../web.config</c> (or another user's avatar key) and then have it deleted.
/// </summary>
public sealed class ProfileImageStorageSafetyTests : IAsyncLifetime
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

    private const string OwnUpload = "uploads/ghayluser/0123456789abcdef0123456789abcdef_me.png";

    [Fact]
    public void Avatar_Keys_Remain_Compatible_With_Stored_Local_And_Public_Urls()
    {
        var key = StorageUploadKeys.NewKey<GhaylUser>("me.png");
        key.ShouldStartWith("uploads/ghayluser/");
        StorageUploadKeys.IsUploadOf<GhaylUser>(key).ShouldBeTrue();
        StorageUploadKeys.IsUploadOf<GhaylUser>(OwnUpload).ShouldBeTrue();
        StorageUploadKeys.IsUploadOf<GhaylUser>($"https://cdn.example.com/public/{OwnUpload}").ShouldBeTrue();
        StorageUploadKeys.IsUploadOf<GhaylUser>("uploads/other/0123456789abcdef0123456789abcdef_me.png").ShouldBeFalse();
    }

    private readonly UserManager<GhaylUser> _userManager;
    private readonly SignInManager<GhaylUser> _signInManager;
    private readonly IStorageService _storageService;

    public ProfileImageStorageSafetyTests()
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
    }

    private UserProfileService CreateSut()
    {
        var tenant = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        tenant.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(new AppTenantInfo("root", "root")));
        return new(_userManager, _signInManager, _storageService, tenant,
            Substitute.For<IRequestContextService>(), new IdentityErrorDescriber());
    }

    private async Task<GhaylUser> UserWithImageAsync(string? imageUrl)
    {
        var user = new GhaylUser
        {
            Id = "u1",
            Email = "u@example.com",
            UserName = "u",
            ImageUrl = imageUrl is null ? null : new Uri(imageUrl, UriKind.RelativeOrAbsolute),
        };
        await _accounts.BindAsync(_userManager, user);
        _userManager.UpdateAsync(user).Returns(_ => SaveProfileAsync());
        return user;
    }

    private async Task<IdentityResult> SaveProfileAsync()
    {
        await _accounts.Database.SaveChangesAsync(TestContext.Current.CancellationToken);
        return IdentityResult.Success;
    }

    [Fact]
    public async Task Deletion_retains_an_avatar_still_referenced_by_a_second_account()
    {
        var user = await UserWithImageAsync(OwnUpload);
        var second = new GhaylUser
        {
            Id = "u2", UserName = "second", Email = "second@example.test", ImageUrl = user.ImageUrl,
        };
        await _accounts.BindAsync(_userManager, second);
        await CreateSut().UpdateAsync("u1", "First", "Last", string.Empty, null!, true, null, null,
            TestContext.Current.CancellationToken);
        user.ImageUrl.ShouldBeNull();
        second.ImageUrl!.OriginalString.ShouldBe(OwnUpload);
        await _storageService.DidNotReceiveWithAnyArgs().RemoveAsync(default!, default);
    }

    [Fact]
    public async Task A_failed_profile_update_cannot_remove_the_prior_file()
    {
        var user = await UserWithImageAsync(OwnUpload);
        _userManager.UpdateAsync(user).Returns(IdentityResult.Failed(new IdentityError { Code = "Rejected" }));
        await Should.ThrowAsync<CustomException>(() => CreateSut().UpdateAsync(
            "u1", "First", "Last", string.Empty, null!, true, null, null, TestContext.Current.CancellationToken));
        user.ImageUrl!.OriginalString.ShouldBe(OwnUpload);
        await _storageService.DidNotReceiveWithAnyArgs().RemoveAsync(default!, default);
    }

    [Fact]
    public async Task Foreign_profiles_are_absent_from_lists_reads_and_updates()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var other = _accounts.OpenOtherTenant();
        var foreign = new GhaylUser
        {
            Id = "foreign", UserName = "foreign", Email = "foreign@example.test",
            ImageUrl = new Uri(OwnUpload, UriKind.Relative),
        };
        other.Users.Add(foreign);
        await other.SaveChangesAsync(ct);
        await _accounts.BindAsync(_userManager);
        var service = CreateSut();
        (await service.GetCountAsync(ct)).ShouldBe(0);
        (await service.GetListAsync(ct)).ShouldBeEmpty();
        await Should.ThrowAsync<CustomException>(() => service.GetAsync(foreign.Id, ct));
        await Should.ThrowAsync<CustomException>(() => service.SetImageUrlAsync(foreign.Id, null, ct));
        await Should.ThrowAsync<CustomException>(() => service.UpdateAsync(
            foreign.Id, "First", "Last", string.Empty, null!, true, null, null, ct));
        await other.Entry(foreign).ReloadAsync(ct);
        foreign.ImageUrl.OriginalString.ShouldBe(OwnUpload);
        await _userManager.DidNotReceive().UpdateAsync(Arg.Any<GhaylUser>());
        await _storageService.DidNotReceiveWithAnyArgs().RemoveAsync(default!, default);
    }

    [Theory]
    [InlineData("../../web.config")]
    [InlineData("..\\..\\appsettings.json")]
    [InlineData("https://bucket.s3.amazonaws.com/public/tenants/other/user/2026/11/0123/secret.pdf")]
    [InlineData("https://cdn.example.com/avatars/me.png")]
    public async Task UpdateAsync_Should_NotDeleteTheStoredValue_When_ItIsNotAnAvatarThisServiceUploaded(string storedImageUrl)
    {
        await UserWithImageAsync(storedImageUrl);

        await CreateSut().UpdateAsync("u1", "First", "Last", string.Empty, null!, deleteCurrentImage: true, null, null, CancellationToken.None);

        await _storageService.DidNotReceiveWithAnyArgs().RemoveAsync(default!, default);
    }

    [Fact]
    public async Task UpdateAsync_Should_DeleteTheAvatar_When_ThisServiceUploadedIt()
    {
        var user = await UserWithImageAsync(OwnUpload);

        await CreateSut().UpdateAsync("u1", "First", "Last", string.Empty, null!, deleteCurrentImage: true, null, null, CancellationToken.None);

        await _storageService.Received(1).RemoveAsync(OwnUpload, Arg.Any<CancellationToken>());
        user.ImageUrl.ShouldBeNull();
    }

    [Fact]
    public async Task SetImageUrlAsync_Should_Reject_AnotherStoredUpload()
    {
        await UserWithImageAsync(OwnUpload);
        const string victimsAvatar = "/uploads/ghayluser/fedcba9876543210fedcba9876543210_victim.png";

        var ex = await Should.ThrowAsync<CustomException>(
            () => CreateSut().SetImageUrlAsync("u1", victimsAvatar, CancellationToken.None));

        ex.StatusCode.ShouldBe(System.Net.HttpStatusCode.BadRequest);
        await _userManager.DidNotReceive().UpdateAsync(Arg.Any<GhaylUser>());
    }

    [Fact]
    public async Task SetImageUrlAsync_Should_Accept_AnExternalUrl_And_TheCurrentAvatar()
    {
        var user = await UserWithImageAsync(OwnUpload);

        await CreateSut().SetImageUrlAsync("u1", OwnUpload, CancellationToken.None);
        await CreateSut().SetImageUrlAsync("u1", "https://cdn.example.com/avatars/me.png", CancellationToken.None);

        user.ImageUrl!.OriginalString.ShouldBe("https://cdn.example.com/avatars/me.png");
    }
}
