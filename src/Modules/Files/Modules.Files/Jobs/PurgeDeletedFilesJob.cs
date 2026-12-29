using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Jobs.Cleanup;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Files.Jobs;

public sealed class PurgeDeletedFilesJob
{
    private readonly IServiceScopeFactory _scopes;
    private readonly IOptions<FilesOptions> _options;
    private readonly ILogger<PurgeDeletedFilesJob> _logger;

    public PurgeDeletedFilesJob(IServiceScopeFactory scopeFactory, IStorageService storage, IQuotaService quotas,
        IOptions<FilesOptions> options, ILogger<PurgeDeletedFilesJob> logger)
    {
        // A scheduled instance can predate tenant selection. Never reuse either injected service
        // to mutate another tenant, or add a second credit after the metered provider's refund.
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(quotas);
        _scopes = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    [AutomaticRetry(Attempts = 2, DelaysInSeconds = new[] { 300, 1800 })]
    public Task RunAsync(CancellationToken cancellationToken) =>
        FileCleanupRun.RunAsync(_scopes, _logger, _options.Value.SoftDeleteRetentionDays, cancellationToken);
}
