using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Modules.Organizations.Contracts.Authorization;
using GhaylStack.Modules.Organizations.Contracts.v1;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Organizations.Features.v1.GetUnitHistory;

public static class GetUnitHistoryEndpoint
{
    internal static RouteHandlerBuilder MapGetUnitHistoryEndpoint(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/units/{id:guid}/history", async (Guid id, IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(new GetUnitHistoryQuery(id), ct).ConfigureAwait(false)))
            .WithName("GetUnitHistory").RequirePermission(OrganizationsPermissions.View);
}
