using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Webhooks.Contracts.Dtos;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookDeliveries;
using GhaylStack.Modules.Webhooks.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Webhooks.Features.v1.GetWebhookDeliveries;

public sealed class GetWebhookDeliveriesQueryHandler(WebhookDbContext dbContext)
    : IQueryHandler<GetWebhookDeliveriesQuery, PagedResponse<WebhookDeliveryDto>>
{
    public async ValueTask<PagedResponse<WebhookDeliveryDto>> Handle(
        GetWebhookDeliveriesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var history =
            from attempt in dbContext.Deliveries.AsNoTracking()
            where attempt.SubscriptionId == query.SubscriptionId
            orderby attempt.AttemptedAtUtc descending, attempt.Id descending
            select new WebhookDeliveryDto
            {
                Id = attempt.Id,
                SubscriptionId = attempt.SubscriptionId,
                EventType = attempt.EventType,
                HttpStatusCode = attempt.HttpStatusCode,
                Success = attempt.Success,
                AttemptCount = attempt.AttemptCount,
                AttemptedAtUtc = attempt.AttemptedAtUtc,
                ErrorMessage = attempt.ErrorMessage
            };

        return await WebhookDbContext.ReadPageAsync(history, query.PageNumber, query.PageSize, cancellationToken)
            .ConfigureAwait(false);
    }
}
