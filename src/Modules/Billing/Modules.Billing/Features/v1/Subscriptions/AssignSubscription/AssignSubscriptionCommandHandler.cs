using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.v1.Subscriptions;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Features.v1.Plans;
using GhaylStack.Modules.Billing.IntegrationEventHandlers;
using Mediator;

namespace GhaylStack.Modules.Billing.Features.v1.Subscriptions.AssignSubscription;

public sealed class AssignSubscriptionCommandHandler(
    BillingDbContext dbContext,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor)
    : ICommandHandler<AssignSubscriptionCommand, Guid>
{
    public async ValueTask<Guid> Handle(AssignSubscriptionCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = new BillingReadScope(tenantAccessor).Target(command.TenantId);
        var plan = await ActivePlan.RequireAsync(dbContext, command.PlanKey, cancellationToken);
        return await TenantSubscriptionMaintenance.ReplaceAsync(
            dbContext, tenant, plan.Id, DateTime.UtcNow, null, cancellationToken);
    }
}
