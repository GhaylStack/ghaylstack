using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Contracts.v1.Invoices;
using GhaylStack.Modules.Billing.Data;
using Mediator;

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.GetInvoices;

public sealed class GetInvoicesQueryHandler(
    BillingDbContext dbContext,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    : IQueryHandler<GetInvoicesQuery, PagedResponse<InvoiceDto>>
{
    public ValueTask<PagedResponse<InvoiceDto>> Handle(GetInvoicesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var scope = new BillingReadScope(tenantAccessor);
        return BillingReadPage.InvoicesAsync(dbContext, scope.ListFilter(query.TenantId),
            query.Status, query.PeriodYear, query.PeriodMonth, query.PageNumber, query.PageSize, cancellationToken);
    }
}
