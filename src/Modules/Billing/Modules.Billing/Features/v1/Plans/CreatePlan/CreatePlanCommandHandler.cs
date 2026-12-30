using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using Mediator;

namespace GhaylStack.Modules.Billing.Features.v1.Plans.CreatePlan;

public sealed class CreatePlanCommandHandler(BillingDbContext dbContext) : ICommandHandler<CreatePlanCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreatePlanCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        BillingPlan plan = CreateGlobalPlan(command);
        dbContext.Plans.Add(plan);
        await dbContext.SaveChangesAsync(cancellationToken);
        return plan.Id;
    }

    private static BillingPlan CreateGlobalPlan(CreatePlanCommand command)
    {
        return BillingPlan.Create(
            key: command.Key,
            name: command.Name,
            currency: command.Currency,
            monthlyBasePrice: command.MonthlyBasePrice,
            overageRates: command.OverageRates,
            interval: command.Interval,
            annualPrice: command.AnnualPrice);
    }
}
