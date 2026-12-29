using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Webhooks.Contracts.Dtos;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookSubscriptions;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Domain;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Webhooks.Features.v1.GetWebhookSubscriptions;

public sealed class GetWebhookSubscriptionsQueryHandler(
    WebhookDbContext dbContext)
    : IQueryHandler<GetWebhookSubscriptionsQuery, PagedResponse<WebhookSubscriptionDto>>
{
    public async ValueTask<PagedResponse<WebhookSubscriptionDto>> Handle(
        GetWebhookSubscriptionsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var rows = dbContext.Subscriptions.AsNoTracking()
            .OrderByDescending(row => row.CreatedAtUtc)
            .ThenByDescending(row => row.Id)
            .Select(row => new WebhookSubscriptionDto
            {
                Id = row.Id,
                Url = row.Url,
                Events = WebhookSubscription.ParseEvents(row.EventsCsv),
                IsActive = row.IsActive,
                CreatedAtUtc = row.CreatedAtUtc
            });

        return await WebhookDbContext.ReadPageAsync(rows, query.PageNumber, query.PageSize, cancellationToken)
            .ConfigureAwait(false);
    }
}
