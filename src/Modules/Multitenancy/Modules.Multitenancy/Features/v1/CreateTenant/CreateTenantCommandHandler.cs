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
    TimeProvider timeProvider)
    : ICommandHandler<CreateTenantCommand, CreateTenantCommandResponse>
{
    public async ValueTask<CreateTenantCommandResponse> Handle(
        CreateTenantCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        var requestedKey = string.IsNullOrWhiteSpace(command.PlanKey)
            ? billingOptions.Value.DefaultPlanKey
            : command.PlanKey;
        var term = await mediator.Send(new GetPlanTermQuery(requestedKey), cancellationToken).ConfigureAwait(false);
        if (term is null || term.PlanId == Guid.Empty || term.TermMonths <= 0 || string.IsNullOrWhiteSpace(term.Key))
        {
            throw new InvalidOperationException("Multitenancy.InvalidBillingTerm");
        }

        cancellationToken.ThrowIfCancellationRequested();
        var start = timeProvider.GetUtcNow().UtcDateTime;
        var end = start.AddMonths(term.TermMonths);
        var owner = await tenantService.CreateAsync(
            command.Id, command.Name, command.ConnectionString, command.AdminEmail,
            command.Issuer, term.Key, end, cancellationToken).ConfigureAwait(false);

        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        cancellationToken.ThrowIfCancellationRequested();
        var run = await StartAsync(owner, command.AdminPassword, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(owner, run.TenantId, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(run.CorrelationId))
        {
            throw new InvalidOperationException("Multitenancy.InvalidProvisioningRun");
        }

        var subscription = new TenantSubscribedIntegrationEvent(
            Id: Guid.NewGuid(),
            OccurredOnUtc: start,
            TenantId: owner,
            CorrelationId: run.CorrelationId,
            Source: "Multitenancy",
            PlanId: term.PlanId,
            PlanKey: term.Key,
            PeriodStartUtc: start,
            PeriodEndUtc: end);
        await outbox.AddAsync(subscription, cancellationToken).ConfigureAwait(false);

        return new CreateTenantCommandResponse(owner, run.CorrelationId, run.Status.ToString());
    }

    private Task<Provisioning.TenantProvisioning> StartAsync(string owner, string password, CancellationToken ct)
    {
        if (passwordBuffer is TenantInitialPasswordBuffer buffer && provisioningService is TenantProvisioningService service)
        {
            var enrollment = buffer.Prepare(owner, password);
            return StartWithEnrollmentAsync(service, owner, enrollment, ct);
        }

        // Legacy adapters have no reservation boundary or generation handle.
        // An exception alone does not prove that a worker was never accepted.
        passwordBuffer.Store(owner, password);
        return provisioningService.StartAsync(owner, ct);
    }

    private static async Task<Provisioning.TenantProvisioning> StartWithEnrollmentAsync(
        TenantProvisioningService service, string owner, TenantInitialPasswordBuffer.Enrollment enrollment,
        CancellationToken ct)
    {
        using (enrollment)
        {
            return await service.StartCoreAsync(owner, enrollment, ct).ConfigureAwait(false);
        }
    }
}
