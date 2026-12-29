using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace GhaylStack.Framework.Storage.Local;

/// <summary>Enable retirement only for a private, local volume whose writers all acquire the provider fence.</summary>
public sealed class LocalRetirementOptions
{
    public bool ExclusiveManagedWriters { get; set; }
}

/// <summary>
/// A bounded set of persistent lock files coordinates all managed writers on the same volume.
/// Never unlink the file on release. Unlinking could give another process a different lock inode.
/// </summary>
internal static class LocalObjectFence
{
    internal static async Task<FileStream?> EnterAsync(LocalObjectPaths paths, LocalObject target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!LocalObjectPaths.IsManagedFile(target.Key))
        {
            return null;
        }

        paths.CheckSpelling(target);
        var folder = Path.Combine(paths.Root, "staging", ".fences");
        if (!paths.IsSafe(folder, allowDirectory: true))
        {
            throw new IOException("The managed storage fence directory is unsafe.");
        }

        Directory.CreateDirectory(folder);
        var stripe = SHA256.HashData(Encoding.UTF8.GetBytes(target.Key.ToUpperInvariant()))[0];
        var name = $"{stripe:x2}.lock";
        var fence = new LocalObject($"staging/.fences/{name}", Path.Combine(folder, name));
        var start = Stopwatch.GetTimestamp();
        var options = new FileStreamOptions
        {
            Mode = FileMode.OpenOrCreate,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        while (true)
        {
            token.ThrowIfCancellationRequested();
            paths.CheckSpelling(fence);
            FileStream lease;
            try
            {
                lease = new FileStream(fence.Path, options);
            }
            catch (IOException ex) when (Busy(ex) && Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(30))
            {
                await Task.Delay(25, token).ConfigureAwait(false);
                continue;
            }

            try
            {
                paths.CheckSpelling(fence);
                paths.CheckSpelling(target);
                token.ThrowIfCancellationRequested();
                return lease;
            }
            catch
            {
                await lease.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
    }

    private static bool Busy(IOException error)
    {
        var code = error.HResult & 0xffff;
        return OperatingSystem.IsWindows() ? code is 32 or 33 : code is 11 or 35;
    }

    internal static void RequireExclusive(FileStream lease)
    {
        // Certain mounts or runtime settings silently disable file locking. Refuse to
        // retire anything if even a second local provider could acquire this stripe.
        try
        {
            using var probe = new FileStream(lease.Name, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex) when (Busy(ex))
        {
            return;
        }

        throw new IOException("Exclusive managed storage fencing is unavailable.");
    }
}
