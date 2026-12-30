using System.Net;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.v1.TwoFactor;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1.TwoFactor.Disable;
using Microsoft.AspNetCore.Identity;
using NSubstitute;

namespace Identity.Tests.Handlers;

public sealed class DisableTwoFactorContractTests
{
    private readonly ICurrentUser _actor = Substitute.For<ICurrentUser>();
    private readonly GhaylUser _account = new() { IsActive = true, TwoFactorEnabled = true };
    private readonly UserManager<GhaylUser> _users = Substitute.For<UserManager<GhaylUser>>(
        Substitute.For<IUserStore<GhaylUser>>(), null, null, null, null, null, null, null, null);

    public DisableTwoFactorContractTests()
    {
        var id = Guid.NewGuid();
        _account.Id = id.ToString();
        _actor.GetUserId().Returns(id);
        _actor.IsAuthenticated().Returns(true);
        _actor.GetTenant().Returns("contract-tenant");
        _actor.GetUserClaims().Returns(Array.Empty<System.Security.Claims.Claim>());
        _users.FindByIdAsync(_account.Id).Returns(_account);
    }

    [Theory]
    [InlineData("")]
    [InlineData("incorrect value")]
    public async Task InvalidCredentialRejectsWithoutRetiringTheAuthenticator(string attempt)
    {
        _users.CheckPasswordAsync(_account, Arg.Any<string>()).Returns(false);
        var handler = new DisableTwoFactorCommandHandler(_users, _actor);
        var failure = await Assert.ThrowsAsync<CustomException>(() =>
            handler.Handle(new DisableTwoFactorCommand(attempt), TestContext.Current.CancellationToken).AsTask());

        Assert.Equal(HttpStatusCode.Unauthorized, failure.StatusCode);
        Assert.Equal("Identity.CurrentPasswordIncorrect", failure.MessageKey);
        Assert.True(_account.TwoFactorEnabled);
        await _users.DidNotReceive().SetTwoFactorEnabledAsync(Arg.Any<GhaylUser>(), Arg.Any<bool>());
        await _users.DidNotReceive().ResetAuthenticatorKeyAsync(Arg.Any<GhaylUser>());
    }

    [Fact]
    public async Task ValidCredentialDisablesBeforeKeyRetirement()
    {
        string supplied = Guid.NewGuid().ToString();
        _users.CheckPasswordAsync(_account, supplied).Returns(true);
        _users.SetTwoFactorEnabledAsync(_account, false).Returns(IdentityResult.Success);
        _users.ResetAuthenticatorKeyAsync(_account).Returns(IdentityResult.Success);
        var handler = new DisableTwoFactorCommandHandler(_users, _actor);
        Assert.True(await handler.Handle(new DisableTwoFactorCommand(supplied), TestContext.Current.CancellationToken));

        Received.InOrder(() =>
        {
            _ = _users.CheckPasswordAsync(_account, supplied);
            _ = _users.SetTwoFactorEnabledAsync(_account, false);
            _ = _users.ResetAuthenticatorKeyAsync(_account);
        });
    }
}
