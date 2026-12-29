using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Billing.Data;

public sealed partial class BillingDbInitializer(
    BillingDbContext dbContext,
    ILogger<BillingDbInitializer> logger,
    IOptions<BillingCurrencyOptions> currencyOptions) : IDbInitializer
{
    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var database = dbContext.Database;
        var pending = await database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false);
        if (!pending.Any())
        {
            return;
        }

        await database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        ReportMigration(logger);
    }

    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var plans = dbContext.Plans;
        if (plans.Local.Count != 0 || await plans.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        string currency = currencyOptions.Value.DefaultCurrency;
        BillingPlan[] initial =
        [
            BillingPlan.Create("free", "Free", currency, 0m),
            BillingPlan.Create("pro", "Pro", currency, 29m),
            BillingPlan.Create("pro-annual", "Pro (Annual)", currency, 29m,
                interval: PlanInterval.Yearly, annualPrice: 290m)
        ];

        plans.AddRange(initial);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            // A failed save must not leave unsaved defaults that look like an existing catalog.
            foreach (var plan in initial)
            {
                dbContext.Entry(plan).State = EntityState.Detached;
            }

            throw;
        }
    }

    [LoggerMessage(1, LogLevel.Information, "Applied pending billing migrations.")]
    private static partial void ReportMigration(ILogger logger);
}
