using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.v1.RenewTenant;
using GhaylStack.Modules.Multitenancy.Services;
using Mediator;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Multitenancy.Features.v1.RenewTenant;

public sealed class RenewTenantCommandHandler(
    ITenantService tenantService,
    IMediator mediator,
    IOutboxWriter outbox,
    IOptions<TenantBillingOptions> billingOptions,
    TimeProvider timeProvider)
    : ICommandHandler<RenewTenantCommand, RenewTenantCommandResponse>
{
    public async ValueTask<RenewTenantCommandResponse> Handle(
        RenewTenantCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(command.TenantId);

        if (tenantService is not TenantService catalog || outbox is not ITransactionalOutboxWriter writer)
        {
            throw new InvalidOperationException("Multitenancy.TransactionalRenewalRequired");
        }

        return await catalog.RenewSubscriptionAsync(command, mediator, writer,
            billingOptions.Value.DefaultPlanKey, timeProvider, cancellationToken).ConfigureAwait(false);
    }
}
