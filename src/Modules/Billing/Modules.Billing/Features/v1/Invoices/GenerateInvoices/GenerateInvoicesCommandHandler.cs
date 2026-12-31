using System;
using System.Threading;
using System.Threading.Tasks;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.v1.Invoices;
using GhaylStack.Modules.Billing.Localization;
using GhaylStack.Modules.Billing.Services;
using Mediator;

namespace GhaylStack.Modules.Billing.Features.v1.Invoices.GenerateInvoices;

public sealed class GenerateInvoicesCommandHandler : ICommandHandler<GenerateInvoicesCommand, int>
{
    private readonly IBillingService _billing;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenantAccessor;

    public GenerateInvoicesCommandHandler(
        IBillingService billing,
        IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    {
        _billing = billing;
        _tenantAccessor = tenantAccessor;
    }

    public async ValueTask<int> Handle(GenerateInvoicesCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        RequireRootOperator();

        return await _billing.GenerateInvoicesForAllTenantsAsync(
            command.PeriodYear, command.PeriodMonth, cancellationToken).ConfigureAwait(false);
    }

    private void RequireRootOperator()
    {
        var scope = new BillingReadScope(_tenantAccessor);
        if (!scope.IsRoot)
        {
            var denial = new ForbiddenException("Only the root operator may generate invoices across tenants.");
            denial.Localized<BillingResources>("Billing.OnlyRootOperatorMayGenerateInvoices");
            throw denial;
        }
    }
}
