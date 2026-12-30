using GhaylStack.Modules.Files.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Modules.Files.Services;

/// <summary>Compatibility for an unconfigured local host. Never provides content-bound evidence.</summary>
internal sealed class NoOpFileScanner : IFileScanner
{
    private readonly IHostEnvironment? _localHost;
    private readonly IConfigurationSection? _settings;

    public NoOpFileScanner()
    {
    }

    internal NoOpFileScanner(IHostEnvironment localHost, IConfigurationSection settings)
    {
        _localHost = localHost;
        _settings = settings;
    }

    public ValueTask<ScanStatus> ScanAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Recheck the host and configuration. A changed environment must never inherit the local exception.
        var local = _localHost is not null && (_localHost.IsDevelopment() || _localHost.IsEnvironment("Testing"));
        return ValueTask.FromResult(local && _settings is not null && !_settings.Exists() &&
            !string.IsNullOrWhiteSpace(storageKey) ? ScanStatus.Clean : ScanStatus.ScanFailed);
    }
}
