using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.RevokeSession;
using GhaylStack.Modules.Identity.Localization;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.RevokeSession;

public sealed class RevokeSessionCommandHandler(
    ISessionService sessionService,
    ICurrentUser currentUser) : ICommandHandler<RevokeSessionCommand, bool>
{
    public async ValueTask<bool> Handle(
        RevokeSessionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        var actor = currentUser.IsAuthenticated() ? currentUser.GetUserId() : Guid.Empty;
        if (actor == Guid.Empty)
        {
            throw new UnauthorizedException("Identity.InvalidCredentials").Localized<IdentityResources>("Identity.InvalidCredentials");
        }

        var result = await sessionService.RevokeSessionAsync(
            command.SessionId, actor.ToString("D"), "User requested", cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }
}
