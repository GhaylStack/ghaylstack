using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using GhaylStack.Modules.Billing.Localization;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Billing.Features.v1.Plans;

internal static class ActivePlan
{
    internal static async Task<BillingPlan> RequireAsync(
        BillingDbContext db, string planKey, CancellationToken cancellationToken)
    {
        var key = BillingPlan.CanonicalKey(planKey);
        return await db.Plans.AsNoTracking()
            .FirstOrDefaultAsync(plan => plan.IsActive && plan.Key == key, cancellationToken)
            ?? throw new NotFoundException($"Active plan with key '{planKey}' not found.")
                .Localized<BillingResources>("Billing.ActivePlanNotFound", planKey);
    }
}
