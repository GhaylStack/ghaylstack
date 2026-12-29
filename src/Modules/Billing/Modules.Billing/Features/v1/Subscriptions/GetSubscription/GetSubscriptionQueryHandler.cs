using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Contracts.v1.Subscriptions;
using GhaylStack.Modules.Billing.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Billing.Features.v1.Subscriptions.GetSubscription;

public sealed class GetSubscriptionQueryHandler(
    BillingDbContext dbContext,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    : IQueryHandler<GetSubscriptionQuery, SubscriptionDto?>
{
    public async ValueTask<SubscriptionDto?> Handle(GetSubscriptionQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var tenant = new BillingReadScope(tenantAccessor).Target(query.TenantId);
        var active = from term in dbContext.Subscriptions.AsNoTracking()
                     join plan in dbContext.Plans.AsNoTracking() on term.PlanId equals plan.Id
                     where term.TenantId == tenant && term.Status == SubscriptionStatus.Active
                     select new SubscriptionDto(term.Id, term.TenantId, term.PlanId, plan.Key,
                         term.StartUtc, term.EndUtc, term.Status);

        return await active.FirstOrDefaultAsync(cancellationToken);
    }
}
