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

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.ApproveTopupRequest
{
    public sealed class ApproveTopupRequestCommandHandler(
        BillingDbContext db,
        IBillingService billing,
        IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
        : ICommandHandler<ApproveTopupRequestCommand, Guid>
    {
        public async ValueTask<Guid> Handle(ApproveTopupRequestCommand command, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(command);

            return await TopupAuthorization.Approval.ApplyAsync(
                db, tenantAccessor, command.Id, ApproveAsync, cancellationToken).ConfigureAwait(false);

            async Task<Guid> ApproveAsync(TopupRequest request, CancellationToken token)
            {
                var invoice = await billing.CreateTopupInvoiceAsync(request.TenantId, request.Id, token)
                    .ConfigureAwait(false);
                return invoice.Id;
            }
        }
    }
}

namespace GhaylStack.Modules.Billing.Features.v1.Wallets
{
    internal sealed class TopupAuthorization(Func<CustomException> createDenial)
    {
        internal static TopupAuthorization Approval { get; } = new(static () =>
            new UnauthorizedException("You can only approve top-up requests for your own tenant.")
                .Localized<BillingResources>("Billing.CannotApproveTopupForOtherTenant"));

        internal static TopupAuthorization Rejection { get; } = new(static () =>
            new UnauthorizedException("You can only reject top-up requests for your own tenant.")
                .Localized<BillingResources>("Billing.CannotRejectTopupForOtherTenant"));

        internal Task<Guid> ApplyAsync(
            BillingDbContext db,
            IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
            Guid id,
            Func<TopupRequest, CancellationToken, Task<Guid>> decide,
            CancellationToken cancellationToken)
        {
            var scope = new BillingReadScope(tenantAccessor);
            cancellationToken.ThrowIfCancellationRequested();

            return TopupDecision.ApplyAsync(db, id, DecideIfAuthorizedAsync, cancellationToken);

            Task<Guid> DecideIfAuthorizedAsync(TopupRequest request, CancellationToken token)
            {
                if (!scope.CanAccess(request.TenantId))
                {
                    throw createDenial();
                }

                return decide(request, token);
            }
        }
    }
}
