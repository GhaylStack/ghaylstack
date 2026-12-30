using AutoFixture;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ConfirmEmail;
using GhaylStack.Modules.Identity.Features.v1.Users.ConfirmEmail;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Identity.Tests.Handlers;

public sealed class ConfirmEmailCommandHandlerTests
{
    private readonly Fixture _data = new();
    private readonly IUserService _users = Substitute.For<IUserService>();
    private readonly ConfirmEmailCommandHandler _handler;

    public ConfirmEmailCommandHandlerTests()
    {
        _handler = new ConfirmEmailCommandHandler(_users);
    }

    [Fact]
    public async Task Handle_Should_CallConfirmEmailAsync_WithCorrectParameters()
    {
        var request = _data.Create<ConfirmEmailCommand>();
        const string confirmation = "Email confirmed.";
        _users.ConfirmEmailAsync(request.UserId, request.Code, request.Tenant, Arg.Any<CancellationToken>())
            .Returns(confirmation);

        var response = await _handler.Handle(request, CancellationToken.None);

        response.ShouldBe(confirmation);
        await _users.Received(1).ConfirmEmailAsync(
            request.UserId, request.Code, request.Tenant, Arg.Any<CancellationToken>());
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
        var request = _data.Create<ConfirmEmailCommand>();
        using var cancellation = new CancellationTokenSource();

        await _handler.Handle(request, cancellation.Token);

        await _users.Received(1).ConfirmEmailAsync(
            request.UserId, request.Code, request.Tenant, cancellation.Token);
    }
}
