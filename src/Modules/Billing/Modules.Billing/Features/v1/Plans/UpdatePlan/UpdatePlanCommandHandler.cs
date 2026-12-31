using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using GhaylStack.Modules.Billing.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Billing.Features.v1.Plans.UpdatePlan;

public sealed class UpdatePlanCommandHandler(BillingDbContext dbContext)
    : ICommandHandler<UpdatePlanCommand, Guid>
{
    public async ValueTask<Guid> Handle(UpdatePlanCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        var id = command.PlanId;
        var plan = await ReadForUpdateAsync(id, cancellationToken).ConfigureAwait(false)
            ?? throw PlanNotFound(id);

        plan.Update(
            name: command.Name,
            monthlyBasePrice: command.MonthlyBasePrice,
            overageRates: command.OverageRates,
            interval: command.Interval,
            annualPrice: command.AnnualPrice);

        _ = await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return plan.Id;
    }

    private Task<BillingPlan?> ReadForUpdateAsync(Guid id, CancellationToken cancellationToken)
    {
        // Query storage even for tracked keys, then let EF resolve the existing instance.
        return dbContext.Plans.AsTracking()
            .FirstOrDefaultAsync(plan => plan.Id == id, cancellationToken);
    }

    private static Exception PlanNotFound(Guid id) =>
        new NotFoundException($"Plan {id:D} not found.")
            .Localized<BillingResources>("Billing.PlanNotFound", id);
}
