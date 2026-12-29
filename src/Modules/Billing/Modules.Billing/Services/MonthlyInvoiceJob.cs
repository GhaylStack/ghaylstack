using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Billing.Services;

public sealed class MonthlyInvoiceJob(
    IBillingService billing, TimeProvider timeProvider, ILogger<MonthlyInvoiceJob> logger)
{
    private static readonly Action<ILogger, int, int, int, Exception?> Completed =
        LoggerMessage.Define<int, int, int>(LogLevel.Information, new EventId(1, nameof(MonthlyInvoiceJob)),
            "Generated {DraftCount} invoice drafts for {Year}-{Month}");

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var period = timeProvider.GetUtcNow().UtcDateTime.AddMonths(-1);
        var count = await billing.GenerateInvoicesForAllTenantsAsync(period.Year, period.Month, cancellationToken);
        Completed(logger, count, period.Year, period.Month, null);
    }
}
