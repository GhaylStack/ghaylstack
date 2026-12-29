using System.Buffers;

namespace GhaylStack.Framework.Storage.Local;

internal static class LocalConditionalWrite
{
    private const int BlockSize = 64 * 1024;

    internal static async Task<bool> PublishAsync(LocalObjectPaths paths, LocalObject target, Stream content,
        long maximum, long? expected, Func<ValueTask<bool>> authorized, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!content.CanRead || maximum <= 0 || expected is <= 0 || expected > maximum)
        {
            throw new InvalidDataException("The upload metadata is invalid.");
        }

        if (paths.HasRegularFile(target))
        {
            return false;
        }

        var folder = Directory.CreateDirectory(Path.GetDirectoryName(target.Path)!);
        paths.CheckSpelling(target);
        var temp = Path.Combine(folder.FullName, $".{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                BlockSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
            created = true;
            await using (output.ConfigureAwait(false))
            {
                await CopyBoundedAsync(content, output, expected ?? maximum, expected.HasValue, token).ConfigureAwait(false);
                await output.FlushAsync(token).ConfigureAwait(false);
            }

            using var fence = await LocalObjectFence.EnterAsync(paths, target, token).ConfigureAwait(false);
            if (!await authorized().ConfigureAwait(false))
            {
                throw new UnauthorizedAccessException("Upload authorization is no longer valid.");
            }

            token.ThrowIfCancellationRequested();
            paths.CheckSpelling(target);
            if (!paths.IsSafe(temp))
            {
                throw new IOException("The upload object is no longer in protected storage.");
            }

            try
            {
                // Publish a completed sibling. Never truncate or replace an existing object.
                File.Move(temp, target.Path, overwrite: false);
                created = false;
                return true;
            }
            catch (IOException error) when (AlreadyExists(error) && paths.HasRegularFile(target))
            {
                return false;
            }
        }
        finally
        {
            if (created)
            {
                DiscardTemporary(paths, temp);
            }
        }
    }

    private static bool AlreadyExists(IOException error)
    {
        var code = error.HResult & 0xffff;
        return OperatingSystem.IsWindows() ? code is 80 or 183 : code == 17;
    }

    private static async Task CopyBoundedAsync(Stream source, Stream target, long limit, bool exact,
        CancellationToken token)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(BlockSize);
        try
        {
            var left = limit;
            while (left > 0)
            {
                var count = (int)Math.Min(BlockSize, left);
                var read = await source.ReadAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                if (read == 0)
                {
                    if (exact || left == limit)
                    {
                        throw new InvalidDataException("The upload ended before the expected length.");
                    }

                    return;
                }

                await target.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                left -= read;
            }

            if (await source.ReadAsync(buffer.AsMemory(0, 1), token).ConfigureAwait(false) != 0)
            {
                throw new InvalidDataException("The upload exceeded the expected length.");
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    private static void DiscardTemporary(LocalObjectPaths paths, string temporary)
    {
        try
        {
            if (paths.IsSafe(temporary))
            {
                File.Delete(temporary);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A protected temporary file may need recovery. Preserve the original write failure.
        }
    }
}
