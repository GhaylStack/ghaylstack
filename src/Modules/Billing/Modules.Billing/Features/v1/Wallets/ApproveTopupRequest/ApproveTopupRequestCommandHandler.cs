using System;
using System.Threading;
using System.Threading.Tasks;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using GhaylStack.Modules.Billing.Localization;
using GhaylStack.Modules.Billing.Services;
using Mediator;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.ApproveTopupRequest;

public sealed class ApproveTopupRequestCommandHandler(
    BillingDbContext db,
    IBillingService billing,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    : ICommandHandler<ApproveTopupRequestCommand, Guid>
{
    public ValueTask<Guid> Handle(ApproveTopupRequestCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var scope = new BillingReadScope(tenantAccessor);
        cancellationToken.ThrowIfCancellationRequested();

        return new(TopupDecision.ApplyAsync(db, command.Id, ApproveAsync, cancellationToken));

        async Task<Guid> ApproveAsync(TopupRequest request, CancellationToken token)
        {
            if (!scope.CanAccess(request.TenantId))
            {
                throw new UnauthorizedException("You can only approve top-up requests for your own tenant.")
                    .Localized<BillingResources>("Billing.CannotApproveTopupForOtherTenant");
            }

            var invoice = await billing.CreateTopupInvoiceAsync(request.TenantId, request.Id, token)
                .ConfigureAwait(false);
            return invoice.Id;
        }
    }
}
