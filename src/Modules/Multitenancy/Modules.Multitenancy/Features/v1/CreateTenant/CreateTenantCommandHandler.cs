using System;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.Events;
using GhaylStack.Modules.Multitenancy.Contracts.v1.CreateTenant;
using GhaylStack.Modules.Multitenancy.Provisioning;
using GhaylStack.Modules.Multitenancy.Services;
using Mediator;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Multitenancy.Features.v1.CreateTenant;

public sealed class CreateTenantCommandHandler(
    ITenantService tenantService,
    ITenantProvisioningService provisioningService,
    ITenantInitialPasswordBuffer passwordBuffer,
    IMediator mediator,
    IOutboxWriter outbox,
    IOptions<TenantBillingOptions> billingOptions,
    TimeProvider timeProvider) : ICommandHandler<CreateTenantCommand, CreateTenantCommandResponse>
{
    public async ValueTask<CreateTenantCommandResponse> Handle(
        CreateTenantCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        var key = string.IsNullOrWhiteSpace(command.PlanKey) ? billingOptions.Value.DefaultPlanKey : command.PlanKey;
        var term = await mediator.Send(new GetPlanTermQuery(key), cancellationToken).ConfigureAwait(false);
        if (term is null || term.PlanId == Guid.Empty || term.TermMonths <= 0 || string.IsNullOrWhiteSpace(term.Key))
        {
            throw new InvalidOperationException("Multitenancy.InvalidBillingTerm");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var start = timeProvider.GetUtcNow().UtcDateTime;
        var end = start.AddMonths(term.TermMonths);
        var owner = await tenantService.CreateAsync(
            command.Id,
            command.Name,
            command.ConnectionString,
            command.AdminEmail,
            command.Issuer,
            term.Key,
            end,
            cancellationToken).ConfigureAwait(false);

        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        cancellationToken.ThrowIfCancellationRequested();
        var run = await StartProvisioningAsync(owner, command.AdminPassword, cancellationToken).ConfigureAwait(false);
        if (run is null || !string.Equals(owner, run.TenantId, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(run.CorrelationId))
        {
            throw new InvalidOperationException("Multitenancy.InvalidProvisioningRun");
        }

        var subscription = new TenantSubscribedIntegrationEvent(
            Guid.NewGuid(),
            start,
            owner,
            run.CorrelationId,
            "Multitenancy",
            term.PlanId,
            term.Key,
            start,
            end);
        await outbox.AddAsync(subscription, cancellationToken).ConfigureAwait(false);
        return new CreateTenantCommandResponse(owner, run.CorrelationId, run.Status.ToString());
    }

    private async Task<global::GhaylStack.Modules.Multitenancy.Provisioning.TenantProvisioning> StartProvisioningAsync(
        string owner,
        string password,
        CancellationToken cancellationToken)
    {
        if (passwordBuffer is TenantInitialPasswordBuffer buffer
            && provisioningService is TenantProvisioningService service)
        {
            using var enrollment = buffer.Prepare(owner, password);
            return await service.StartCoreAsync(owner, enrollment, cancellationToken).ConfigureAwait(false);
        }

        // A worker can already own the handoff by the time an adapter reports failure.
        passwordBuffer.Store(owner, password);
        return await provisioningService.StartAsync(owner, cancellationToken).ConfigureAwait(false);
    }
}
