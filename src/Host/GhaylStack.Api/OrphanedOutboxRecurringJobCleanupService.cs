using System;
using System.Threading;
using System.Threading.Tasks;
using Hangfire;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Api;

internal sealed class OrphanedOutboxRecurringJobCleanupService : BackgroundService
{
    private const string ObsoleteSuffix = "-outbox-dispatcher";

    private static readonly Action<ILogger, Exception?> ReportRemoval =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(0),
            "Removed an obsolete recurring outbox dispatcher.");

    private static readonly Action<ILogger, string, Exception?> ReportFailure =
        LoggerMessage.Define<string>(
            LogLevel.Debug,
            new EventId(2104, nameof(ReportFailure)),
            "Startup reconciliation of recurring outbox dispatchers failed with category {FailureCategory}.");

    private readonly JobStorage _storage;
    private readonly IRecurringJobManager _recurringJobs;
    private readonly ILogger<OrphanedOutboxRecurringJobCleanupService> _logger;

    public OrphanedOutboxRecurringJobCleanupService(
        JobStorage storage,
        IRecurringJobManager recurringJobs,
        ILogger<OrphanedOutboxRecurringJobCleanupService> logger)
    {
        _storage = storage;
        _recurringJobs = recurringJobs;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken).ConfigureAwait(false);
        stoppingToken.ThrowIfCancellationRequested();

        try
        {
            Reconcile(stoppingToken);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // Check for shutdown after disposal and keep provider details out of diagnostics.
            stoppingToken.ThrowIfCancellationRequested();
            var category = failure is TimeoutException ? "timeout" : "provider";
            ReportFailure(_logger, category, null);
        }

        stoppingToken.ThrowIfCancellationRequested();
    }

    private void Reconcile(CancellationToken stoppingToken)
    {
        var connection = _storage.GetConnection();
        var cancelling = false;
        try
        {
            stoppingToken.ThrowIfCancellationRequested();
            var identifiers = connection.GetAllItemsFromSet("recurring-jobs");
            stoppingToken.ThrowIfCancellationRequested();

            foreach (var identifier in identifiers)
            {
                stoppingToken.ThrowIfCancellationRequested();
                if (!identifier.EndsWith(ObsoleteSuffix, StringComparison.Ordinal))
                {
                    continue;
                }

                _recurringJobs.RemoveIfExists(identifier);
                ReportRemoval(_logger, null);
                stoppingToken.ThrowIfCancellationRequested();
            }
        }
        catch (OperationCanceledException)
        {
            cancelling = true;
            throw;
        }
        finally
        {
            try
            {
                connection.Dispose();
            }
            catch (Exception) when (cancelling)
            {
                // Preserve the original cancellation even if the provider also fails on disposal.
            }
        }
    }
}
