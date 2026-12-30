using GhaylStack.Modules.Files.Domain;

namespace GhaylStack.Modules.Files.Services;

/// <summary>Signals missing scan capability. This implementation cannot attest to uploaded content.</summary>
internal sealed class NoOpFileScanner : IFileScanner
{
    public ValueTask<ScanStatus> ScanAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ScanStatus.ScanFailed);
    }
}
