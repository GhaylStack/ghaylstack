using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Jobs.Cleanup;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Files.Jobs;

public sealed class PurgeOrphanedFilesJob
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PurgeOrphanedFilesJob> _logger;

    public PurgeOrphanedFilesJob(IServiceScopeFactory scopeFactory, IStorageService storage,
        ILogger<PurgeOrphanedFilesJob> logger)
    {
        // Preserve the scheduled activation contract. Resolve storage again inside each tenant.
        ArgumentNullException.ThrowIfNull(storage);
        _scopes = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    [AutomaticRetry(Attempts = 3, DelaysInSeconds = new[] { 30, 120, 600 })]
    public Task RunAsync(CancellationToken cancellationToken) =>
        FileCleanupRun.RunAsync(_scopes, _logger, deletedRetentionDays: null, cancellationToken);
}
