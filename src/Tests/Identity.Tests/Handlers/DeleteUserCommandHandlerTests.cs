using AutoFixture;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.DeleteUser;
using GhaylStack.Modules.Identity.Features.v1.Users.DeleteUser;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Identity.Tests.Handlers;

public sealed class DeleteUserCommandHandlerTests
{
    private readonly Fixture _data = new();
    private readonly IUserService _users = Substitute.For<IUserService>();
    private readonly DeleteUserCommandHandler _handler;

    public DeleteUserCommandHandlerTests()
    {
        _handler = new DeleteUserCommandHandler(_users);
    }

    [Fact]
    public async Task Handle_Should_CallDeleteAsync_WithCorrectUserId()
    {
        var accountId = _data.Create<string>();
        var request = new DeleteUserCommand(accountId);

        await _handler.Handle(request, CancellationToken.None);

        await _users.Received(1).DeleteAsync(accountId, CancellationToken.None);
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
        var accountId = _data.Create<string>();
        var request = new DeleteUserCommand(accountId);
        using var cancellation = new CancellationTokenSource();

        await _handler.Handle(request, cancellation.Token);

        await _users.Received(1).DeleteAsync(accountId, cancellation.Token);
    }

    [Fact]
    public async Task Handle_Should_ThrowException_When_UserServiceThrows()
    {
        var request = _data.Create<DeleteUserCommand>();
        _users.When(service => service.DeleteAsync(Arg.Any<string>(), CancellationToken.None))
            .Do(_ => throw new InvalidOperationException("User not found"));

        var failure = await Should.ThrowAsync<InvalidOperationException>(async () =>
        {
            await _handler.Handle(request, CancellationToken.None).ConfigureAwait(true);
        });

        failure.Message.ShouldBe("User not found");
    }
}
