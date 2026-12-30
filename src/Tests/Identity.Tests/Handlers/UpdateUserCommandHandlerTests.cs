using AutoFixture;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.UpdateUser;
using GhaylStack.Modules.Identity.Features.v1.Users.UpdateUser;
using Mediator;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Identity.Tests.Handlers;

public sealed class UpdateUserCommandHandlerTests
{
    private readonly Fixture _values = new();
    private readonly IUserService _users = Substitute.For<IUserService>();
    private readonly UpdateUserCommandHandler _handler;

    public UpdateUserCommandHandlerTests() => _handler = new(_users);

    [Fact]
    public async Task Handle_Should_CallUpdateAsync_WithCorrectParameters()
    {
        var update = _values.Create<UpdateUserCommand>();

        var result = await _handler.Handle(update, CancellationToken.None);

        result.ShouldBe(Unit.Value);
        await _users.Received(1).UpdateAsync(
            update.Id,
            update.FirstName ?? string.Empty,
            update.LastName ?? string.Empty,
            update.PhoneNumber ?? string.Empty,
            Arg.Is<FileUploadRequest>(image => image == update.Image),
            update.DeleteCurrentImage,
            update.Locale,
            update.ExpectedConcurrencyStamps,
            CancellationToken.None);
    }

    [Fact]
    public async Task Handle_Should_ForwardExpectedConcurrencyStamps_When_CallerSentIfMatch()
    {
        var update = _values.Create<UpdateUserCommand>();
        update.ExpectedConcurrencyStamps = new List<string> { "stamp-a", "stamp-b" };

        await _handler.Handle(update, CancellationToken.None);

        await _users.Received(1).UpdateAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<FileUploadRequest>(), Arg.Any<bool>(), Arg.Any<string?>(),
            Arg.Is<IReadOnlyList<string>?>(stamps =>
                stamps != null && stamps.SequenceEqual(new[] { "stamp-a", "stamp-b" })),
            CancellationToken.None);
    }

    [Fact]
    public async Task Handle_Should_HandleNullOptionalFields_WithEmptyStrings()
    {
        var id = _values.Create<string>();
        var update = new UpdateUserCommand
        {
            Id = id,
            FirstName = null,
            LastName = null,
            PhoneNumber = null,
            Image = null,
            DeleteCurrentImage = true
        };

        await _handler.Handle(update, CancellationToken.None);

        await _users.Received(1).UpdateAsync(
            id, string.Empty, string.Empty, string.Empty,
            Arg.Is<FileUploadRequest>(image => image == null), true, update.Locale, null, CancellationToken.None);
    }

    [Fact]
    public async Task Handle_Should_ThrowArgumentNullException_When_CommandIsNull()
    {
        await Should.ThrowAsync<ArgumentNullException>(
            async () => await _handler.Handle(null!, CancellationToken.None).ConfigureAwait(true));
    }

    [Fact]
    public async Task Handle_Should_ThrowException_When_UserServiceThrows()
    {
        var update = _values.Create<UpdateUserCommand>();
        _users.When(service => service.UpdateAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<FileUploadRequest>(), Arg.Any<bool>(), Arg.Any<string?>(),
            Arg.Any<IReadOnlyList<string>?>()))
            .Do(_ => throw new InvalidOperationException("Update failed"));

        var error = await Should.ThrowAsync<InvalidOperationException>(
            async () => await _handler.Handle(update, CancellationToken.None).ConfigureAwait(true));

        error.Message.ShouldBe("Update failed");
    }
}
