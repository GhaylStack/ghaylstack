using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Modules.Organizations.Contracts.Authorization;
using GhaylStack.Modules.Organizations.Contracts.v1;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Organizations.Features.v1.SaveUnitType;

public static class SetUnitTypeEndpoint
{
    internal static RouteHandlerBuilder MapSetUnitTypeEndpoint(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/types", async (SaveUnitTypeCommand command, IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(command, ct).ConfigureAwait(false)))
            .WithName("SetUnitType").RequirePermission(OrganizationsPermissions.ManageHierarchy);
}
