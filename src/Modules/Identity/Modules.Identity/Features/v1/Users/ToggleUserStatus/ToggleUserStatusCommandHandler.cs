using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.ToggleUserStatus;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.ToggleUserStatus;

public sealed class ToggleUserStatusCommandHandler(IUserService userService)
    : ICommandHandler<ToggleUserStatusCommand, Unit>
{
    public async ValueTask<Unit> Handle(ToggleUserStatusCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        var target = RequireText(command.UserId, nameof(command.UserId));

        await userService.ToggleStatusAsync(command.ActivateUser, target, cancellationToken)
            .ConfigureAwait(false);
        return default;
    }

    private static string RequireText(string? value, string fieldName)
        => string.IsNullOrWhiteSpace(value)
            ? throw new ArgumentException("A user identifier is required.", fieldName)
            : value;
}
