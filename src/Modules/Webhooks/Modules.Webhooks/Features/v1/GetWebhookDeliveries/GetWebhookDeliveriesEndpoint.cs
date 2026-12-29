using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Modules.Webhooks.Contracts.Authorization;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookDeliveries;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Webhooks.Features.v1.GetWebhookDeliveries;

public static class GetWebhookDeliveriesEndpoint
{
    internal static RouteHandlerBuilder MapGetWebhookDeliveriesEndpoint(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/subscriptions/{subscriptionId:guid}/deliveries",
            static async (Guid subscriptionId, int pageNumber, int pageSize, ISender sender, CancellationToken cancellationToken) =>
            {
                var page = await sender.Send(new GetWebhookDeliveriesQuery(subscriptionId, pageNumber, pageSize), cancellationToken).ConfigureAwait(false);
                return TypedResults.Ok(page);
            })
            .WithName("GetWebhookDeliveries")
            .WithSummary("List webhook deliveries for a subscription")
            .RequirePermission(WebhooksPermissions.Subscriptions.View);
}
