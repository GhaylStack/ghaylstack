using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.GetMySessions;
using GhaylStack.Modules.Identity.Localization;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.GetMySessions;

public sealed class GetMySessionsQueryHandler(
    ISessionService sessionService,
    ICurrentUser currentUser) : IQueryHandler<GetMySessionsQuery, List<UserSessionDto>>
{
    public async ValueTask<List<UserSessionDto>> Handle(
        GetMySessionsQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        var actor = currentUser.IsAuthenticated() ? currentUser.GetUserId() : Guid.Empty;
        if (actor == Guid.Empty)
        {
            throw new UnauthorizedException("Identity.InvalidCredentials").Localized<IdentityResources>("Identity.InvalidCredentials");
        }

        var result = await sessionService.GetUserSessionsAsync(actor.ToString("D"), cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return result;
    }
}
