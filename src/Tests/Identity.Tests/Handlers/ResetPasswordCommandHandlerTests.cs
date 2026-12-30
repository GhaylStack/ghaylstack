using AutoFixture;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ResetPassword;
using GhaylStack.Modules.Identity.Features.v1.Users.ResetPassword;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Identity.Tests.Handlers;

public sealed class ResetPasswordCommandHandlerTests
{
    private readonly Fixture _data = new();
    private readonly IUserService _users = Substitute.For<IUserService>();
    private readonly ResetPasswordCommandHandler _handler;

    public ResetPasswordCommandHandlerTests()
    {
        _handler = new ResetPasswordCommandHandler(_users);
    }

    [Fact]
    public async Task Handle_Should_CallResetPasswordAsync_WithCorrectParameters()
    {
        var request = _data.Create<ResetPasswordCommand>();

        var response = await _handler.Handle(request, CancellationToken.None);

        response.ShouldBe("Password has been reset.");
        await _users.Received(1).ResetPasswordAsync(
            request.Email, request.Password, request.Token, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_Should_ThrowArgumentNullException_When_CommandIsNull()
    {
        await Should.ThrowAsync<ArgumentNullException>(async () =>
        {
            await _handler.Handle(null!, CancellationToken.None).ConfigureAwait(true);
        });
    }

    [Fact]
    public async Task Handle_Should_PassCancellationToken_ToUserService()
    {
        var request = _data.Create<ResetPasswordCommand>();
        using var cancellation = new CancellationTokenSource();

        await _handler.Handle(request, cancellation.Token);

        await _users.Received(1).ResetPasswordAsync(
            request.Email, request.Password, request.Token, cancellation.Token);
    }
}
