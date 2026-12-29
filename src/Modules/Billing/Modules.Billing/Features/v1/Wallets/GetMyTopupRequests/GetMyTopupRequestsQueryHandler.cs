using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;
using GhaylStack.Modules.Billing.Data;
using Mediator;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.GetMyTopupRequests;

public sealed class GetMyTopupRequestsQueryHandler(
    BillingDbContext dbContext,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    : IQueryHandler<GetMyTopupRequestsQuery, PagedResponse<TopupRequestDto>>
{
    public ValueTask<PagedResponse<TopupRequestDto>> Handle(GetMyTopupRequestsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var scope = new BillingReadScope(tenantAccessor);
        return BillingReadPage.TopupsAsync(dbContext, scope.TenantId,
            query.Status, query.PageNumber, query.PageSize, cancellationToken);
    }
}
