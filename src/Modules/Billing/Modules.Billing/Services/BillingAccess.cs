using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Domain;
using GhaylStack.Modules.Billing.Localization;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Billing.Services;

internal static class BillingAccess
{
    internal static string RequireTenant(IMultiTenantContextAccessor<AppTenantInfo> accessor)
    {
        var id = accessor.MultiTenantContext?.TenantInfo?.Id;
        return string.IsNullOrWhiteSpace(id)
            ? throw new UnauthorizedException("A tenant context is required.").Localized("Error.TenantContextRequired")
            : id;
    }

    internal static void EnsureOwner(string expected, string actual)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            throw new UnauthorizedException("A tenant context is required.").Localized("Error.TenantContextRequired");
        }
    }

    internal static async Task<Invoice> FindInvoiceAsync(
        IQueryable<Invoice> source, string tenantId, Guid invoiceId, CancellationToken cancellationToken)
    {
        var root = string.Equals(tenantId, MultitenancyConstants.Root.Id, StringComparison.Ordinal);
        var visible = root ? source : source.Where(i => i.TenantId == tenantId);
        var invoice = await visible.SingleOrDefaultAsync(i => i.Id == invoiceId, cancellationToken).ConfigureAwait(false);
        if (invoice is null || (!root && !string.Equals(invoice.TenantId, tenantId, StringComparison.Ordinal)))
        {
            throw MissingInvoice(invoiceId);
        }

        return invoice;
    }

    internal static CustomException MissingInvoice(Guid invoiceId) =>
        new NotFoundException("The invoice was not found.").Localized<BillingResources>("Billing.InvoiceNotFound", invoiceId);
}
