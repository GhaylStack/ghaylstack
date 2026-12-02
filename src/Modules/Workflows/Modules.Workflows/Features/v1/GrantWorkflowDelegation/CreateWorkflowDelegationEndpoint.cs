using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Modules.Workflows.Contracts;
using GhaylStack.Modules.Workflows.Contracts.v1;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Workflows.Features.v1.GrantWorkflowDelegation;

public static class CreateWorkflowDelegationEndpoint
{
    internal static RouteHandlerBuilder MapCreateWorkflowDelegationEndpoint(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/delegations", async (GrantWorkflowDelegationCommand command, IMediator mediator, CancellationToken ct) =>
            Results.Ok(await mediator.Send(command, ct).ConfigureAwait(false)))
            .WithName("CreateWorkflowDelegation").RequirePermission(WorkflowPermissions.Delegate)
            .WithIdempotency();
}
