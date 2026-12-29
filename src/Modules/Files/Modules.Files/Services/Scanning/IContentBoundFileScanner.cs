using GhaylStack.Modules.Files.Domain;

namespace GhaylStack.Modules.Files.Services;

/// <summary>Verifies the scan input against the SHA-256 digest computed by the upload finalizer.</summary>
public interface IContentBoundFileScanner : IFileScanner
{
    ValueTask<ScanStatus> ScanAsync(
        string storageKey,
        ReadOnlyMemory<byte> expectedSha256,
        CancellationToken cancellationToken = default);
}
