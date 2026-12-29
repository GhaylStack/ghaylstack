using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.Events;
using GhaylStack.Modules.Multitenancy.Contracts.v1.RenewTenant;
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

        var tenantId = command.TenantId;
        var current = await tenantService.GetStatusAsync(tenantId, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(current.Id, tenantId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Multitenancy.InvalidTenantStatus");
        }

        var requestedKey = string.IsNullOrWhiteSpace(command.PlanKey) ? current.Plan : command.PlanKey;
        if (string.IsNullOrWhiteSpace(requestedKey))
        {
            requestedKey = billingOptions.Value.DefaultPlanKey;
        }

        var term = await mediator.Send(new GetPlanTermQuery(requestedKey), cancellationToken).ConfigureAwait(false);
        if (term is null || term.PlanId == Guid.Empty || term.TermMonths <= 0 || string.IsNullOrWhiteSpace(term.Key))
        {
            throw new InvalidOperationException("Multitenancy.InvalidBillingTerm");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var renewal = await tenantService.RenewAsync(
            tenantId, term.Key, term.TermMonths, cancellationToken).ConfigureAwait(false);

        var notification = new TenantRenewedIntegrationEvent(
            Id: Guid.NewGuid(),
            OccurredOnUtc: timeProvider.GetUtcNow().UtcDateTime,
            TenantId: tenantId,
            CorrelationId: Guid.NewGuid().ToString("D"),
            Source: "Multitenancy",
            PlanId: term.PlanId,
            PlanKey: term.Key,
            PeriodStartUtc: renewal.PeriodStartUtc,
            PeriodEndUtc: renewal.ValidUpto,
            PlanChanged: renewal.PlanChanged);
        await outbox.AddAsync(notification, cancellationToken).ConfigureAwait(false);

        return new RenewTenantCommandResponse(tenantId, renewal.ValidUpto, term.Key, renewal.PlanChanged);
    }
}
