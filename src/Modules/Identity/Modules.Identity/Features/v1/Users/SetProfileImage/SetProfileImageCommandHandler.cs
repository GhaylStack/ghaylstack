using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Users.SetProfileImage;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Users.SetProfileImage;

public sealed class SetProfileImageCommandHandler(IUserProfileService profileService, ICurrentUser currentUser)
    : ICommandHandler<SetProfileImageCommand, Unit>
{
    public async ValueTask<Unit> Handle(SetProfileImageCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        var subject = AuthenticatedAccount.RequireId(currentUser,
            static () => new UnauthorizedException("No current user.").Localized("Error.NoCurrentUser"));
        await profileService.SetImageUrlAsync(subject, command.ImageUrl, cancellationToken).ConfigureAwait(false);
        return default;
    }
}
