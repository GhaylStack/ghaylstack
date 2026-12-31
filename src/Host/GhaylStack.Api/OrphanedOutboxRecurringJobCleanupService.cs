using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Hangfire;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Api;

[SuppressMessage("Performance", "CA1812:Avoid uninstantiated internal classes",
    Justification = "Microsoft dependency injection constructs this internal service from the host registration.")]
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

        ExceptionDispatchInfo? cancellation = null;
        try
        {
            using var connection = _storage.GetConnection();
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
            catch (OperationCanceledException stopped)
            {
                // Retain the original cancellation across a potentially failing Dispose call.
                cancellation = ExceptionDispatchInfo.Capture(stopped);
            }
        }
        catch (Exception failure) when (failure is not OperationCanceledException || cancellation is not null)
        {
            cancellation?.Throw();
            stoppingToken.ThrowIfCancellationRequested();
            var category = failure is TimeoutException ? "timeout" : "provider";
            ReportFailure(_logger, category, null);
        }

        cancellation?.Throw();
        stoppingToken.ThrowIfCancellationRequested();
    }
}
