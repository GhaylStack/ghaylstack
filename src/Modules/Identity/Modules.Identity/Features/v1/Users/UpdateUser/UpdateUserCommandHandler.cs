using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.UpdateUser;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.UpdateUser;

public sealed class UpdateUserCommandHandler(IUserService userService)
    : ICommandHandler<UpdateUserCommand, Unit>
{
    public async ValueTask<Unit> Handle(UpdateUserCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        // UpdateAsync predates the nullable upload field. Null preserves the no-upload operation.
        await userService.UpdateAsync(
            command.Id, command.FirstName ?? string.Empty, command.LastName ?? string.Empty,
            command.PhoneNumber ?? string.Empty, command.Image!, command.DeleteCurrentImage,
            command.Locale, command.ExpectedConcurrencyStamps, cancellationToken).ConfigureAwait(false);
        return default;
    }
}
