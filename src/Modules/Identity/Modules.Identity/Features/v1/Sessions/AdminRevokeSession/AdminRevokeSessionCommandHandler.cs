using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.AdminRevokeSession;
using GhaylStack.Modules.Identity.Services;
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

        // A separate lookup cannot protect an owner check across a concurrent change.
        if (sessionService is not SessionService authority || currentUser.GetTenant() is not { } tenant)
        {
            return false;
        }

        return await authority.RevokeOwnedSessionAsync(
            command.SessionId, command.UserId.ToString("D"), actor, tenant, reason, cancellationToken).ConfigureAwait(false);
    }
}
