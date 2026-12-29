using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.AdminRevokeAllSessions;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.AdminRevokeAllSessions;

public sealed class AdminRevokeAllSessionsCommandHandler(ISessionService sessionService, ICurrentUser currentUser)
    : ICommandHandler<AdminRevokeAllSessionsCommand, int>
{
    public async ValueTask<int> Handle(AdminRevokeAllSessionsCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        var (actor, reason) = AuthenticatedAccount.BindRevocation(currentUser, command.UserId, command.Reason);
        return await sessionService.RevokeAllSessionsForAdminAsync(
            command.UserId.ToString("D"), actor, reason, cancellationToken).ConfigureAwait(false);
    }
}
