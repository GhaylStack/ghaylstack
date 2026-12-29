using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Services;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.GetInvoicePdf;

public sealed class GetInvoicePdfQueryHandler(
    BillingDbContext dbContext,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
    IInvoicePdfRenderer renderer)
    : IQueryHandler<GetInvoicePdfQuery, InvoicePdfResult>
{
    public async ValueTask<InvoicePdfResult> Handle(GetInvoicePdfQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var tenantId = BillingAccess.RequireTenant(tenantAccessor);
        var invoice = await BillingAccess.FindInvoiceAsync(
            dbContext.Invoices.AsNoTracking().Include(i => i.LineItems),
            tenantId, query.InvoiceId, cancellationToken).ConfigureAwait(false);

        var content = await renderer.RenderAsync(invoice.ToDto(), cancellationToken).ConfigureAwait(false);
        return new InvoicePdfResult(content, invoice.InvoiceNumber + ".pdf");
    }
}
