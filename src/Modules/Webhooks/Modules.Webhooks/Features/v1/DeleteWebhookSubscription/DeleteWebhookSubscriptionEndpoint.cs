using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Modules.Webhooks.Contracts.Authorization;
using GhaylStack.Modules.Webhooks.Contracts.v1.DeleteWebhookSubscription;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Webhooks.Features.v1.DeleteWebhookSubscription;

public static class DeleteWebhookSubscriptionEndpoint
{
    internal static RouteHandlerBuilder MapDeleteWebhookSubscriptionEndpoint(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapDelete("/subscriptions/{id:guid}",
            static async (Guid id, ISender sender, CancellationToken cancellationToken) =>
            {
                await sender.Send(new DeleteWebhookSubscriptionCommand(id), cancellationToken).ConfigureAwait(false);
                return TypedResults.NoContent();
            })
            .WithName("DeleteWebhookSubscription")
            .WithSummary("Delete a webhook subscription")
            .RequirePermission(WebhooksPermissions.Subscriptions.Delete);
}
