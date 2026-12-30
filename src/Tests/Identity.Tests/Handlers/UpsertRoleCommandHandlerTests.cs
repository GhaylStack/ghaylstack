using AutoFixture;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Roles.UpsertRole;
using GhaylStack.Modules.Identity.Features.v1.Roles.UpsertRole;
using NSubstitute;
using Shouldly;
using Xunit;

namespace Identity.Tests.Handlers;

public sealed class UpsertRoleCommandHandlerTests
{
    private readonly Fixture _data = new();
    private readonly IRoleService _roles = Substitute.For<IRoleService>();
    private readonly UpsertRoleCommandHandler _handler;

    public UpsertRoleCommandHandlerTests()
    {
        _handler = new UpsertRoleCommandHandler(_roles);
    }

    [Fact]
    public async Task Handle_Should_CallCreateOrUpdateRoleAsync_WithCorrectParameters()
    {
        var request = _data.Create<UpsertRoleCommand>();
        var savedRole = _data.Create<RoleDto>();
        var description = request.Description ?? string.Empty;
        _roles.CreateOrUpdateRoleAsync(request.Id, request.Name, description, Arg.Any<CancellationToken>())
            .Returns(savedRole);

        var response = await _handler.Handle(request, CancellationToken.None);

        response.ShouldBe(savedRole);
        await _roles.Received(1).CreateOrUpdateRoleAsync(
            request.Id, request.Name, description, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_Should_HandleNullDescription_WithEmptyString()
    {
        var roleId = _data.Create<string>();
        var request = new UpsertRoleCommand { Id = roleId, Name = "Admin", Description = null };
        _roles.CreateOrUpdateRoleAsync(roleId, "Admin", string.Empty, Arg.Any<CancellationToken>())
            .Returns(_data.Create<RoleDto>());

        await _handler.Handle(request, CancellationToken.None);

        await _roles.Received(1).CreateOrUpdateRoleAsync(
            roleId, "Admin", string.Empty, Arg.Any<CancellationToken>());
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
    public async Task Handle_Should_PassCancellationToken_ToRoleService()
    {
        var request = _data.Create<UpsertRoleCommand>();
        using var cancellation = new CancellationTokenSource();

        await _handler.Handle(request, cancellation.Token);

        await _roles.Received(1).CreateOrUpdateRoleAsync(
            request.Id, request.Name, request.Description ?? string.Empty, cancellation.Token);
    }
}
