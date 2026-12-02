using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Modules.Organizations.Contracts.Authorization;
using GhaylStack.Modules.Organizations.Contracts.v1;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Organizations.Features.v1.UpdateUnit;

public static class UpdateUnitEndpoint
{
    internal static RouteHandlerBuilder MapUpdateUnitEndpoint(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPut("/units/{id:guid}", async (Guid id, UpdateUnitCommand command, IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(command with { Id = id }, ct).ConfigureAwait(false)))
            .WithName("UpdateUnit").RequirePermission(OrganizationsPermissions.ManageHierarchy);
}
