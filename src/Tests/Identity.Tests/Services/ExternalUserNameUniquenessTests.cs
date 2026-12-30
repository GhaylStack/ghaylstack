using System.Security.Claims;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Localization;
using NSubstitute;

namespace Identity.Tests.Services;

/// <summary>
/// When an external sign-in brings a user name that is already taken, GetOrCreateFromPrincipalAsync
/// derives a new one by appending a random suffix and capping the result at 20 characters. The cap
/// must not cut the random part away, or the "unique" name is the taken name (or a fixed prefix of it).
/// </summary>
public sealed class ExternalUserNameUniquenessTests : IAsyncLifetime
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

    private const int MinimumRandomHexChars = 8;

    private readonly UserManager<GhaylUser> _userManager = Substitute.For<UserManager<GhaylUser>>(
        Substitute.For<IUserStore<GhaylUser>>(), null, null, null, null, null, null, null, null);

    private readonly List<string> _attemptedUserNames = [];

    public ExternalUserNameUniquenessTests()
    {
        // Record the name the service tries to create, then stop the flow there: role and group
        // assignment need a DbContext and are not what this test is about.
        _userManager.CreateAsync(Arg.Do<GhaylUser>(u => _attemptedUserNames.Add(u.UserName!)))
            .Returns(IdentityResult.Failed(new IdentityError { Code = "StopAfterCreate" }));
    }

    private UserRegistrationService CreateSut()
    {
        var tenant = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        tenant.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(new AppTenantInfo("root", "root")));

        return new UserRegistrationService(
            _userManager,
            db: _accounts.Database,
            Substitute.For<IJobService>(),
            Substitute.For<IMailService>(),
            tenant,
            Substitute.For<IOutboxStore>(),
            Substitute.For<IStringLocalizer<IdentityResources>>());
    }

    private async Task<string> AttemptExternalSignInAsync(string takenUserName)
    {
        await _accounts.BindAsync(_userManager, new GhaylUser
        {
            Id = "existing",
            UserName = takenUserName,
            Email = "other@example.test",
            IsActive = true,
        });

        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Email, "new.person@example.com"), new Claim(ClaimTypes.Name, takenUserName)],
            authenticationType: "external"));

        await Should.ThrowAsync<CustomException>(() => CreateSut().GetOrCreateFromPrincipalAsync(principal));

        return _attemptedUserNames[^1];
    }

    [Theory]
    [InlineData("bob")]                          // short: plenty of room for the suffix
    [InlineData("abcdefghijklmnopqr")]           // 18 chars: one hex char survived the cap
    [InlineData("abcdefghijklmnopqrs")]          // 19 chars: only the '_' survived
    [InlineData("christopher.anderson")]         // 20 chars: the taken name came back unchanged
    [InlineData("christopher.anderson.junior")]  // over 20: a fixed prefix of the taken name
    public async Task GetOrCreateFromPrincipalAsync_Should_KeepRandomSuffix_When_UserNameIsTaken(string takenUserName)
    {
        var attempted = await AttemptExternalSignInAsync(takenUserName);

        attempted.ShouldNotBe(takenUserName);
        attempted.Length.ShouldBeLessThanOrEqualTo(20);
        var suffix = attempted[(attempted.LastIndexOf('_', StringComparison.Ordinal) + 1)..];
        suffix.Length.ShouldBeGreaterThanOrEqualTo(MinimumRandomHexChars);
        suffix.ShouldAllBe(c => Uri.IsHexDigit(c));
    }

    [Fact]
    public async Task GetOrCreateFromPrincipalAsync_Should_DeriveDifferentNames_When_SameLongUserNameCollidesTwice()
    {
        var first = await AttemptExternalSignInAsync("christopher.anderson");
        var second = await AttemptExternalSignInAsync("christopher.anderson");

        first.ShouldNotBe(second);
    }
}
