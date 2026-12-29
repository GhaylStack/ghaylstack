using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Webhooks.Contracts.Dtos;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookDeliveries;
using GhaylStack.Modules.Webhooks.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Webhooks.Features.v1.GetWebhookDeliveries;

public sealed class GetWebhookDeliveriesQueryHandler(
    WebhookDbContext dbContext)
    : IQueryHandler<GetWebhookDeliveriesQuery, PagedResponse<WebhookDeliveryDto>>
{
    public async ValueTask<PagedResponse<WebhookDeliveryDto>> Handle(
        GetWebhookDeliveriesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var rows = dbContext.Deliveries.AsNoTracking()
            .Where(row => row.SubscriptionId == query.SubscriptionId)
            .OrderByDescending(row => row.AttemptedAtUtc)
            .ThenByDescending(row => row.Id)
            .Select(row => new WebhookDeliveryDto
            {
                Id = row.Id,
                SubscriptionId = row.SubscriptionId,
                EventType = row.EventType,
                HttpStatusCode = row.HttpStatusCode,
                Success = row.Success,
                AttemptCount = row.AttemptCount,
                AttemptedAtUtc = row.AttemptedAtUtc,
                ErrorMessage = row.ErrorMessage
            });

        return await WebhookDbContext.ReadPageAsync(rows, query.PageNumber, query.PageSize, cancellationToken)
            .ConfigureAwait(false);
    }
}
