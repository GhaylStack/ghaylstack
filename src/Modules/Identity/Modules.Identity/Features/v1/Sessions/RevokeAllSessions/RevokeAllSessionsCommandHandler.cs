using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.RevokeAllSessions;
using GhaylStack.Modules.Identity.Localization;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.RevokeAllSessions;

public sealed class RevokeAllSessionsCommandHandler(
    ISessionService sessionService,
    ICurrentUser currentUser) : ICommandHandler<RevokeAllSessionsCommand, int>
{
    public async ValueTask<int> Handle(
        RevokeAllSessionsCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        var actor = currentUser.IsAuthenticated() ? currentUser.GetUserId() : Guid.Empty;
        if (actor == Guid.Empty)
        {
            throw new UnauthorizedException("Identity.InvalidCredentials").Localized<IdentityResources>("Identity.InvalidCredentials");
        }

        var owner = actor.ToString("D");
        var result = await sessionService.RevokeAllSessionsAsync(
            owner, owner, command.ExceptSessionId, "User requested logout from all devices", cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }
}
