using Hangfire;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Api;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812",
    Justification = "Registered by API startup with AddHostedService and created by the service provider.")]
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
            // The stable event category is safe even when the provider embeds secrets in the exception.
            ReportFailure(logger, error is TimeoutException ? "timeout" : "provider", null);
        }
    }

    private static readonly Action<ILogger, string, Exception?> ReportFailure = LoggerMessage.Define<string>(
        LogLevel.Debug, new EventId(2104, nameof(ReportFailure)),
        "Could not complete startup reconciliation of recurring outbox dispatchers. Failure category {FailureCategory}.");
}
