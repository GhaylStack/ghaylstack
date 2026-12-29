using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.v1.Invoices;
using GhaylStack.Modules.Billing.Localization;
using GhaylStack.Modules.Billing.Services;
using Mediator;

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.GenerateInvoices;

public sealed class GenerateInvoicesCommandHandler(
    IBillingService billing,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    : ICommandHandler<GenerateInvoicesCommand, int>
{
    public async ValueTask<int> Handle(GenerateInvoicesCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (!new BillingReadScope(tenantAccessor).IsRoot)
        {
            throw new ForbiddenException("Only the root operator may generate invoices across tenants.")
                .Localized<BillingResources>("Billing.OnlyRootOperatorMayGenerateInvoices");
        }

        return await billing.GenerateInvoicesForAllTenantsAsync(
            command.PeriodYear, command.PeriodMonth, cancellationToken);
    }
}
