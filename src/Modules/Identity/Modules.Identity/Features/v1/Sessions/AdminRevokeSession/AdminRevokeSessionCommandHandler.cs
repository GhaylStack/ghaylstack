using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.AdminRevokeSession;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.AdminRevokeSession;

public sealed class AdminRevokeSessionCommandHandler(ISessionService sessionService, ICurrentUser currentUser)
    : ICommandHandler<AdminRevokeSessionCommand, bool>
{
    public async ValueTask<bool> Handle(AdminRevokeSessionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        var (actor, reason) = AuthenticatedAccount.BindRevocation(
            currentUser, command.UserId, command.Reason, command.SessionId);

        var session = await sessionService.GetSessionAsync(command.SessionId, cancellationToken).ConfigureAwait(false);
        if (session is null || session.Id != command.SessionId ||
            !string.Equals(session.UserId, command.UserId.ToString("D"), StringComparison.Ordinal))
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return await sessionService.RevokeSessionForAdminAsync(
            command.SessionId, actor, reason, cancellationToken).ConfigureAwait(false);
    }
}
