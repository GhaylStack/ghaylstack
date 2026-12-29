using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage.DTOs;

namespace GhaylStack.Framework.Storage.Services;

/// <summary>
/// Object operations on server-authorized keys. The caller owns the stream returned by DownloadAsync.
/// The Files boundary verifies ownership and the final byte count of presigned uploads.
/// </summary>
public interface IStorageService
{
    Task<string> UploadAsync<T>(FileUploadRequest request, FileType fileType,
        CancellationToken cancellationToken = default) where T : class;

    Task<FileDownloadResponse?> DownloadAsync(string path, CancellationToken cancellationToken = default);

    Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default);

    Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default);

    Task RemoveAsync(string path, CancellationToken cancellationToken = default);

    Task CopyAsync(string sourceKey, string destinationKey, CancellationToken cancellationToken = default);

    Task<PresignedUploadUrl> GenerateUploadUrlAsync(string storageKey, string contentType, long maxBytes,
        TimeSpan ttl, CancellationToken cancellationToken = default);

    Task<Uri> GenerateDownloadUrlAsync(string storageKey, TimeSpan ttl, string? responseContentDisposition = null,
        CancellationToken cancellationToken = default);

    Task<StoredObjectMetadata?> HeadObjectAsync(string storageKey, CancellationToken cancellationToken = default);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1055",
        Justification = "The durable reference can be a storage key, a rooted path or an absolute URL.")]
    string BuildPublicUrl(string storageKey);
}
