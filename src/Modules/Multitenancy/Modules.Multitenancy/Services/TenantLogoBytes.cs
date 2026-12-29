using System.Buffers;

namespace GhaylStack.Modules.Multitenancy.Services;

internal static class TenantLogoBytes
{
    private const int Limit = 512 * 1024;

    public static async Task<byte[]?> ReadAsync(Stream stream, long? reportedSize, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (reportedSize is <= 0 or > Limit || !stream.CanRead)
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
