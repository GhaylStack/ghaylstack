using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using GhaylStack.Modules.Billing.Localization;
using Mediator;

namespace GhaylStack.Modules.Billing.Features.v1.Wallets.RejectTopupRequest;

public sealed class RejectTopupRequestCommandHandler(
    BillingDbContext db,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    : ICommandHandler<RejectTopupRequestCommand, Guid>
{
    public ValueTask<Guid> Handle(RejectTopupRequestCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var scope = new BillingReadScope(tenantAccessor);
        cancellationToken.ThrowIfCancellationRequested();

        return new(TopupDecision.ApplyAsync(db, command.Id, RejectAsync, cancellationToken));

        async Task<Guid> RejectAsync(TopupRequest request, CancellationToken token)
        {
            if (!scope.CanAccess(request.TenantId))
            {
                throw new UnauthorizedException("You can only reject top-up requests for your own tenant.")
                    .Localized<BillingResources>("Billing.CannotRejectTopupForOtherTenant");
            }

            var status = request.Status;
            if (status != TopupRequestStatus.Pending)
            {
                throw new CustomException(
                    $"Top-up request {request.Id} cannot be rejected because it is {status} (only Pending requests can be rejected).",
                    [],
                    HttpStatusCode.Conflict)
                    .Localized<BillingResources>("Billing.TopupRequestCannotBeRejected", request.Id, status);
            }

            request.Reject(command.Reason);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return request.Id;
        }
    }
}
