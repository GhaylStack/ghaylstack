using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Contracts.v1.Invoices;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.GetInvoiceById;

public sealed class GetInvoiceByIdQueryHandler(
    BillingDbContext dbContext,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    : IQueryHandler<GetInvoiceByIdQuery, InvoiceDto>
{
    public async ValueTask<InvoiceDto> Handle(GetInvoiceByIdQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var scope = new BillingReadScope(tenantAccessor);
        var matches = dbContext.Invoices.AsNoTracking().Where(row => row.Id == query.InvoiceId);
        if (!scope.IsRoot)
        {
            matches = matches.Where(row => row.TenantId == scope.TenantId);
        }

        var invoice = await matches.Include(row => row.LineItems).FirstOrDefaultAsync(cancellationToken);
        return invoice?.ToDto() ?? throw new NotFoundException($"Invoice {query.InvoiceId} not found.")
            .Localized<BillingResources>("Billing.InvoiceNotFound", query.InvoiceId);
    }
}
