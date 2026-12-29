using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.GetImpersonationGrants;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Impersonation.GetImpersonationGrants;

public sealed class GetImpersonationGrantsQueryHandler(
    IImpersonationGrantService grantService,
    ICurrentUser currentUser)
    : IQueryHandler<GetImpersonationGrantsQuery, IReadOnlyList<ImpersonationGrantDto>>
{
    public ValueTask<IReadOnlyList<ImpersonationGrantDto>> Handle(
        GetImpersonationGrantsQuery request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        // A blank tenant is a wildcard in the underlying grant query.
        var home = currentUser.GetTenant();
        if (string.IsNullOrWhiteSpace(home))
        {
            throw new UnauthorizedException("Missing tenant context.").Localized("Error.InvalidTenant");
        }

        if (!currentUser.IsAuthenticated())
        {
            throw new UnauthorizedException();
        }

        var target = string.Equals(home, MultitenancyConstants.Root.Id, StringComparison.Ordinal)
            ? request.ImpersonatedTenantId
            : home;

        return new(grantService.ListAsync(
            request.Status, target, request.ActorUserId, request.Take, cancellationToken));
    }
}
