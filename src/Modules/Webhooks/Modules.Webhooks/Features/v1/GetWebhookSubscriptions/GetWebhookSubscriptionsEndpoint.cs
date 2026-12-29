using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Modules.Webhooks.Contracts.Authorization;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookSubscriptions;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Webhooks.Features.v1.GetWebhookSubscriptions;

public static class GetWebhookSubscriptionsEndpoint
{
    internal static RouteHandlerBuilder MapGetWebhookSubscriptionsEndpoint(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGet("/subscriptions",
            static async (int pageNumber, int pageSize, ISender sender, CancellationToken cancellationToken) =>
            {
                var page = await sender.Send(new GetWebhookSubscriptionsQuery(pageNumber, pageSize), cancellationToken).ConfigureAwait(false);
                return TypedResults.Ok(page);
            })
            .WithName("GetWebhookSubscriptions")
            .WithSummary("List webhook subscriptions")
            .RequirePermission(WebhooksPermissions.Subscriptions.View);
}
