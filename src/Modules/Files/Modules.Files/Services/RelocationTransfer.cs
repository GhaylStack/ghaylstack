using System.Buffers;
using System.Security.Cryptography;
using GhaylStack.Framework.Storage.DTOs;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Services.Uploads;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Modules.Files.Services;

/// <summary>Bound all reads by the committed length. Never use a metered copy or delete for a visibility move.</summary>
internal sealed class RelocationTransfer(IStorageService storage, long size, string media)
{
    private const int BlockSize = 64 * 1024;

    internal static async Task<bool> AbsentAsync(IStorageService storage, string key, CancellationToken token)
    {
        if (await storage.HeadObjectAsync(key, token).ConfigureAwait(false) is not null)
        {
            return false;
        }

        var read = await storage.DownloadAsync(key, token).ConfigureAwait(false);
        if (read is null)
        {
            return true;
        }

        await read.Stream.DisposeAsync().ConfigureAwait(false);
        throw new IOException("The file provider returned contradictory observations.");
    }

    internal async Task<bool> TryCreateAsync(IUploadSnapshotStore writer, string source, string target,
        CancellationToken token)
    {
        var read = await OpenAsync(source, token).ConfigureAwait(false);
        await using var lifetime = read.Stream.ConfigureAwait(false);
        return await writer.TryCreateAsync(target, read.Stream, size, media, token).ConfigureAwait(false);
    }

    internal async Task InspectAsync(string candidate, ReadOnlyMemory<byte> expected, IFileScanner? scanner,
        IHostEnvironment? environment, CancellationToken token)
    {
        if (scanner is null || (scanner is NoOpFileScanner && environment?.IsDevelopment() != true &&
            environment?.IsEnvironment("Testing") != true))
        {
            throw UploadBoundary.Unverified();
        }

        await VerifyAsync(candidate, expected, token).ConfigureAwait(false);
        var result = scanner is IContentBoundFileScanner bound
            ? await bound.ScanAsync(candidate, expected, token).ConfigureAwait(false)
            : await scanner.ScanAsync(candidate, token).ConfigureAwait(false);
        if (result != ScanStatus.Clean)
        {
            throw UploadBoundary.Unverified();
        }

        await VerifyAsync(candidate, expected, token).ConfigureAwait(false);
    }

    internal async Task VerifyAsync(string key, ReadOnlyMemory<byte> expected, CancellationToken token)
    {
        var observed = await DigestAsync(key, token).ConfigureAwait(false);
        if (!CryptographicOperations.FixedTimeEquals(observed, expected.Span))
        {
            throw new IOException("The stored file differs from the authorized content.");
        }
    }

    internal async Task<byte[]> DigestAsync(string key, CancellationToken token)
    {
        var metadata = await storage.HeadObjectAsync(key, token).ConfigureAwait(false);
        if (metadata is null || metadata.SizeBytes != size || !SameMedia(metadata.ContentType))
        {
            throw new IOException("The file metadata does not match the committed asset.");
        }

        var read = await OpenAsync(key, token).ConfigureAwait(false);
        await using var lifetime = read.Stream.ConfigureAwait(false);
        var buffer = ArrayPool<byte>.Shared.Rent(BlockSize);
        try
        {
            using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var remaining = size;
            while (remaining > 0)
            {
                var count = (int)Math.Min(remaining, BlockSize);
                var received = await read.Stream.ReadAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                if (received == 0)
                {
                    throw new EndOfStreamException("The stored file is incomplete.");
                }

                digest.AppendData(buffer.AsSpan(0, received));
                remaining -= received;
            }

            if (await read.Stream.ReadAsync(buffer.AsMemory(0, 1), token).ConfigureAwait(false) != 0)
            {
                throw new IOException("The stored file exceeds its declared length.");
            }

            return digest.GetHashAndReset();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    private bool SameMedia(string? value) => media.Equals(value, StringComparison.OrdinalIgnoreCase);

    private async Task<FileDownloadResponse> OpenAsync(string key, CancellationToken token)
    {
        var file = await storage.DownloadAsync(key, token).ConfigureAwait(false) ??
            throw new FileNotFoundException("The authorized source object could not be found.");
        if (file.Stream.CanRead && file.ContentLength == size && file.FileName == Path.GetFileName(key) &&
            SameMedia(file.ContentType) && (!file.Stream.CanSeek || file.Stream.Position == 0 && file.Stream.Length == size))
        {
            return file;
        }

        await file.Stream.DisposeAsync().ConfigureAwait(false);
        throw new IOException("The file stream does not match the committed asset.");
    }
}
