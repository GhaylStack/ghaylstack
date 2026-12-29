using Hangfire;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Api;

internal sealed class OrphanedOutboxRecurringJobCleanupService(
    JobStorage storage,
    IRecurringJobManager recurringJobs,
    ILogger<OrphanedOutboxRecurringJobCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken).ConfigureAwait(false);
        try
        {
            // Only read scheduler identifiers. The current outbox dispatcher runs as a hosted service.
            using var connection = storage.GetConnection();
            stoppingToken.ThrowIfCancellationRequested();
            var ids = connection.GetAllItemsFromSet("recurring-jobs");
            stoppingToken.ThrowIfCancellationRequested();
            foreach (var id in ids)
            {
                stoppingToken.ThrowIfCancellationRequested();
                if (id.EndsWith("-outbox-dispatcher", StringComparison.Ordinal))
                {
                    recurringJobs.RemoveIfExists(id);
                    logger.LogWarning("Removed an obsolete recurring outbox dispatcher.");
                    stoppingToken.ThrowIfCancellationRequested();
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            stoppingToken.ThrowIfCancellationRequested();
            logger.LogDebug("Could not complete startup reconciliation of recurring outbox dispatchers.");
        }
    }
}
