using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Modules.Webhooks.Contracts.Authorization;
using GhaylStack.Modules.Webhooks.Contracts.v1.TestWebhookSubscription;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Webhooks.Features.v1.TestWebhookSubscription;

public static class TestWebhookSubscriptionEndpoint
{
    internal static RouteHandlerBuilder MapTestWebhookSubscriptionEndpoint(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/subscriptions/{id:guid}/test",
            static async (Guid id, ISender sender, CancellationToken cancellationToken) =>
            {
                var success = await sender.Send(new TestWebhookSubscriptionCommand(id), cancellationToken).ConfigureAwait(false);
                return TypedResults.Ok(new { success });
            })
            .WithName("TestWebhookSubscription")
            .WithSummary("Send a test event to a webhook subscription")
            .RequirePermission(WebhooksPermissions.Subscriptions.Test);
}
