using System.Net;
using AutoFixture;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Web.Frontend;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ForgotPassword;
using GhaylStack.Modules.Identity.Features.v1.Users.ForgotPassword;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Identity.Tests.Handlers;

public sealed class ForgotPasswordCommandHandlerTests
{
    private const string AppOrigin = "https://app.example.com";
    private readonly Fixture _data = new();
    private readonly IUserService _users = Substitute.For<IUserService>();
    private readonly IFrontendOriginResolver _origins = Substitute.For<IFrontendOriginResolver>();
    private readonly ForgotPasswordCommandHandler _handler;

    public ForgotPasswordCommandHandlerTests()
    {
        _handler = new ForgotPasswordCommandHandler(_users, _origins);
    }

    [Fact]
    public async Task Handle_Should_CallForgotPasswordAsync_With_ResolvedFrontendOrigin()
    {
        var request = _data.Create<ForgotPasswordCommand>();
        _origins.ResolveForCurrentRequest().Returns(AppOrigin);

        var response = await _handler.Handle(request, CancellationToken.None);

        response.ShouldBe("Password reset email sent.");
        await _users.Received(1).ForgotPasswordAsync(request.Email, AppOrigin, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_Should_Propagate_When_OriginResolverThrows()
    {
        var request = _data.Create<ForgotPasswordCommand>();
        _origins.ResolveForCurrentRequest().Returns(_ => throw new CustomException(
            "The request origin is not an allowed front-end origin.",
            (IEnumerable<string>?)null,
            HttpStatusCode.BadRequest));

        var rejection = await Should.ThrowAsync<CustomException>(async () =>
        {
            await _handler.Handle(request, CancellationToken.None).ConfigureAwait(true);
        });

        rejection.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await _users.DidNotReceive().ForgotPasswordAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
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
        var request = _data.Create<ForgotPasswordCommand>();
        _origins.ResolveForCurrentRequest().Returns(AppOrigin);
        using var cancellation = new CancellationTokenSource();

        await _handler.Handle(request, cancellation.Token);

        await _users.Received(1).ForgotPasswordAsync(request.Email, Arg.Any<string>(), cancellation.Token);
    }
}
