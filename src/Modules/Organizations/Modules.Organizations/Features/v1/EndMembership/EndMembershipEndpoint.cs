using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Modules.Organizations.Contracts.Authorization;
using GhaylStack.Modules.Organizations.Contracts.v1;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Organizations.Features.v1.EndMembership;

public static class EndMembershipEndpoint
{
    internal static RouteHandlerBuilder MapEndMembershipEndpoint(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/units/{id:guid}/memberships/{recordId:guid}/end", async (Guid id, Guid recordId, IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(new EndMembershipCommand(id, recordId), ct).ConfigureAwait(false)))
            .WithName("EndMembership").RequirePermission(OrganizationsPermissions.ManageMembers);
}
