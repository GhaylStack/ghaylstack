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
using ProvisioningRun = global::GhaylStack.Modules.Multitenancy.Provisioning.TenantProvisioning;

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

        var subscription = await ResolveSubscriptionAsync(command.PlanKey, cancellationToken).ConfigureAwait(false);
        var owner = await tenantService.CreateAsync(
            command.Id,
            command.Name,
            command.ConnectionString,
            command.AdminEmail,
            command.Issuer,
            subscription.PlanKey,
            subscription.EndUtc,
            cancellationToken).ConfigureAwait(false);

        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        cancellationToken.ThrowIfCancellationRequested();
        var run = await EnrollAsync(owner, command.AdminPassword, cancellationToken).ConfigureAwait(false);
        var notification = subscription.Subscribed(owner, run.CorrelationId);
        await outbox.AddAsync(notification, cancellationToken).ConfigureAwait(false);
        return new CreateTenantCommandResponse(owner, run.CorrelationId, run.Status.ToString());
    }

    private async ValueTask<Subscription> ResolveSubscriptionAsync(string? requestedKey, CancellationToken cancellationToken)
    {
        var key = string.IsNullOrWhiteSpace(requestedKey) ? billingOptions.Value.DefaultPlanKey : requestedKey;
        var response = await mediator.Send(new GetPlanTermQuery(key), cancellationToken).ConfigureAwait(false);
        return Subscription.FromTerm(response, timeProvider, cancellationToken);
    }

    private async Task<ProvisioningRun> EnrollAsync(string owner, string password, CancellationToken cancellationToken)
    {
        ProvisioningRun run;
        if (passwordBuffer is TenantInitialPasswordBuffer buffer
            && provisioningService is TenantProvisioningService service)
        {
            using var enrollment = buffer.Prepare(owner, password);
            run = await service.StartCoreAsync(owner, enrollment, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // A worker can already own the handoff by the time an adapter reports failure.
            passwordBuffer.Store(owner, password);
            run = await provisioningService.StartAsync(owner, cancellationToken).ConfigureAwait(false);
        }

        if (run is null || !string.Equals(owner, run.TenantId, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(run.CorrelationId))
        {
            throw new InvalidOperationException("Multitenancy.InvalidProvisioningRun");
        }

        return run;
    }

    private readonly record struct Subscription(Guid PlanId, string PlanKey, DateTime StartUtc, DateTime EndUtc)
    {
        public static Subscription FromTerm(
            PlanTermResponse? term,
            TimeProvider clock,
            CancellationToken cancellationToken)
        {
            if (term is null || term.PlanId == Guid.Empty || term.TermMonths <= 0 || string.IsNullOrWhiteSpace(term.Key))
            {
                throw new InvalidOperationException("Multitenancy.InvalidBillingTerm");
            }

            cancellationToken.ThrowIfCancellationRequested();
            var start = clock.GetUtcNow().UtcDateTime;
            return new Subscription(term.PlanId, term.Key, start, start.AddMonths(term.TermMonths));
        }

        public TenantSubscribedIntegrationEvent Subscribed(string owner, string correlationId) =>
            new(Guid.NewGuid(), StartUtc, owner, correlationId, "Multitenancy", PlanId, PlanKey, StartUtc, EndUtc);
    }
}
