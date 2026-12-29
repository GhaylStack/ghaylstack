using System.Buffers;
using System.Security.Cryptography;
using GhaylStack.Framework.Storage.DTOs;
using GhaylStack.Framework.Storage.Services;

namespace GhaylStack.Modules.Files.Services.Uploads;

/// <summary>Use create-only writes and compare independent bounded reads of each object.</summary>
internal sealed class UploadTransfer(IStorageService storage, IUploadSnapshotStore snapshots, long bytes, string media)
{
    private const int BlockSize = 64 * 1024;

    internal async Task<string> CaptureAsync(string source, string candidate, UploadOutcome work, CancellationToken token)
    {
        // A staging PUT can be replayed. A change between the two opens must not escape comparison.
        var digest = await DigestAsync(source, token).ConfigureAwait(false);
        await CreateAsync(source, candidate, token).ConfigureAwait(false);
        work.OwnedCandidate = candidate;
        await VerifyAsync(candidate, digest, token).ConfigureAwait(false);
        return digest;
    }

    internal async Task CreateAsync(string source, string destination, CancellationToken token)
    {
        var file = await OpenAsync(source, token).ConfigureAwait(false);
        await using var lifetime = file.Stream.ConfigureAwait(false);
        if (!await snapshots.TryCreateAsync(destination, file.Stream, bytes, media, token).ConfigureAwait(false))
        {
            throw UploadBoundary.Unverified();
        }
    }

    internal async Task VerifyAsync(string key, string expected, CancellationToken token)
    {
        var metadata = await storage.HeadObjectAsync(key, token).ConfigureAwait(false);
        if (metadata is null || metadata.SizeBytes != bytes ||
            !media.Equals(metadata.ContentType, StringComparison.OrdinalIgnoreCase) ||
            await DigestAsync(key, token).ConfigureAwait(false) != expected)
        {
            throw UploadBoundary.Unverified();
        }
    }

    private async Task<FileDownloadResponse> OpenAsync(string key, CancellationToken token)
    {
        var file = await storage.DownloadAsync(key, token).ConfigureAwait(false) ?? throw UploadBoundary.NoObject();
        if (file.Stream.CanRead && file.ContentLength == bytes && file.FileName == Path.GetFileName(key) &&
            media.Equals(file.ContentType, StringComparison.OrdinalIgnoreCase) &&
            (!file.Stream.CanSeek || (file.Stream.Position == 0 && file.Stream.Length == bytes)))
        {
            return file;
        }

        await file.Stream.DisposeAsync().ConfigureAwait(false);
        throw UploadBoundary.Unverified();
    }

    private async Task<string> DigestAsync(string key, CancellationToken token)
    {
        var file = await OpenAsync(key, token).ConfigureAwait(false);
        await using var lifetime = file.Stream.ConfigureAwait(false);
        var buffer = ArrayPool<byte>.Shared.Rent(BlockSize);
        try
        {
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var left = bytes;
            while (left > 0)
            {
                var count = (int)Math.Min(left, BlockSize);
                var read = await file.Stream.ReadAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                if (read == 0)
                {
                    throw UploadBoundary.Unverified();
                }

                digest.AppendData(buffer.AsSpan(0, read));
                left -= read;
            }

            if (await file.Stream.ReadAsync(buffer.AsMemory(0, 1), token).ConfigureAwait(false) != 0)
            {
                throw UploadBoundary.Unverified();
            }

            return Convert.ToHexStringLower(digest.GetHashAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }
}
