using System.Buffers;
using GhaylStack.Framework.Storage;

namespace GhaylStack.Modules.Multitenancy.Services;

internal static class TenantLogoBytes
{
    private const int Limit = 512 * 1024;

    public static bool IsAllowedSize(long size) => size is > 0 and <= Limit;

    // Only call after the storage service's type and ownership check. Public
    // URLs contain deployment-specific segments outside the logical key.
    public static string? ObjectKey(string verifiedReference)
    {
        var path = verifiedReference;
        if (Uri.TryCreate(verifiedReference, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        {
            path = uri.AbsolutePath;
        }

        var stop = path.AsSpan().IndexOfAny('?', '#');
        var parts = (stop < 0 ? path : path[..stop]).Split('/');
        var root = Array.LastIndexOf(parts, StorageUploadKeys.UploadBasePath);
        if (root < 0 || root != parts.Length - 3 || string.IsNullOrEmpty(parts[^2]) || string.IsNullOrEmpty(parts[^1]))
        {
            return null;
        }

        var isPublic = root > 0 &&
            string.Equals(parts[root - 1] + "/", StorageVisibilityRoot.Public, StringComparison.Ordinal);
        var key = string.Join('/', parts, root, 3);
        return isPublic ? StorageVisibilityRoot.Public + key : key;
    }

    public static async Task<byte[]?> ReadAsync(Stream stream, long? reportedSize, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!stream.CanRead || (reportedSize.HasValue && !IsAllowedSize(reportedSize.Value)))
        {
            return null;
        }

        // Read at most one byte past the limit. Length can be missing, stale,
        // or unsupported by a non-seekable stream from an object store.
        var buffer = ArrayPool<byte>.Shared.Rent(Limit + 1);
        try
        {
            var length = 0;
            while (length <= Limit)
            {
                var count = await stream.ReadAsync(buffer.AsMemory(length, Limit + 1 - length), ct).ConfigureAwait(false);
                if (count == 0)
                {
                    return length == 0 ? null : buffer.AsSpan(0, length).ToArray();
                }

                length += count;
            }

            return null;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }
}
