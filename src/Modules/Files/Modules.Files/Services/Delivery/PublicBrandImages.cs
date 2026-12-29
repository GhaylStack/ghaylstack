using System.Buffers;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.DTOs;
using GhaylStack.Framework.Storage.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Modules.Files.Services.Delivery;

internal interface IPublicBrandFolder
{
    bool Issued(string folder, string key);
}

internal sealed class PublicBrandFolder<T> : IPublicBrandFolder where T : class
{
    private readonly string _folder = StorageUploadKeys.FolderFor<T>();

    public bool Issued(string folder, string key) =>
        folder == _folder && StorageUploadKeys.IsUploadOf<T>(key);
}

internal sealed class PublicBrandImages(IEnumerable<IPublicBrandFolder> folders)
{
    internal const string Root = StorageVisibilityRoot.Public + StorageUploadKeys.UploadBasePath + "/";
    private const int MaxSize = 5 * 1024 * 1024;
    private const int HeaderLength = 8;
    private readonly IPublicBrandFolder[] _folders = folders.ToArray();

    internal async Task ServeAsync(HttpContext context, IServiceScopeFactory scopes, string key)
    {
        var parts = key.Split('/');
        var extension = Path.GetExtension(key);
        if (parts.Length != 4 || !key.StartsWith(Root, StringComparison.Ordinal) || key.Contains('%', StringComparison.Ordinal) ||
            extension.ToUpperInvariant() is not (".JPG" or ".JPEG" or ".PNG" or ".ICO") ||
            _folders.Count(folder => folder.Issued(parts[2], key)) != 1)
        {
            ManagedFileResponse.Reject(context.Response);
            return;
        }

        using var admission = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
        admission.CancelAfter(TimeSpan.FromSeconds(15));
        var token = admission.Token;
        var scope = scopes.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var storage = scope.ServiceProvider.GetRequiredService<IStorageService>();
        var metadata = await storage.HeadObjectAsync(key, token).ConfigureAwait(false);
        if (metadata is not { SizeBytes: > 0 and <= MaxSize } ||
            !ManagedFileReader.AllowedType(parts[3], metadata.ContentType))
        {
            ManagedFileResponse.Reject(context.Response);
            return;
        }

        var file = await storage.DownloadAsync(key, token).ConfigureAwait(false);
        if (file is null)
        {
            ManagedFileResponse.Reject(context.Response);
            return;
        }

        await using var source = file.Stream.ConfigureAwait(false);
        if (!file.Stream.CanRead || file.FileName != parts[3] || file.ContentLength != metadata.SizeBytes ||
            !ManagedFileReader.AllowedType(parts[3], file.ContentType) ||
            !metadata.ContentType.Equals(file.ContentType, StringComparison.OrdinalIgnoreCase) ||
            (file.Stream.CanSeek && file.Stream.Length != metadata.SizeBytes))
        {
            ManagedFileResponse.Reject(context.Response);
            return;
        }

        var size = (int)metadata.SizeBytes;
        var header = new byte[Math.Min(HeaderLength, size)];
        if (file.Stream.CanSeek)
        {
            file.Stream.Position = 0;
        }

        var read = await file.Stream.ReadAtLeastAsync(header, header.Length, false, token).ConfigureAwait(false);
        if (read != header.Length || !FileSignatures.Matches(extension, header))
        {
            ManagedFileResponse.Reject(context.Response);
            return;
        }

        token.ThrowIfCancellationRequested();
        if (file.Stream.CanSeek)
        {
            // The range writer seeks to an absolute position after the signature check.
            await ManagedFileResponse.SendAsync(context, new ManagedFileDownload(file, null, true),
                context.RequestAborted).ConfigureAwait(false);
            return;
        }

        await VerifySequentialBodyAsync(context, file, size, header, token).ConfigureAwait(false);
    }

    private static async Task VerifySequentialBodyAsync(HttpContext context, FileDownloadResponse file,
        int size, byte[] header, CancellationToken token)
    {
        // Verify an exact-size snapshot before sending headers, including for ranges. Never
        // consume more than the declared image length and one extra byte to establish EOF.
        var buffer = ArrayPool<byte>.Shared.Rent(size + 1);
        try
        {
            header.CopyTo(buffer, 0);
            var position = header.Length;
            while (position <= size)
            {
                var count = Math.Min(64 * 1024, size + 1 - position);
                var read = await file.Stream.ReadAsync(buffer.AsMemory(position, count), token).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                position += read;
            }

            if (position != size)
            {
                ManagedFileResponse.Reject(context.Response);
                return;
            }

            token.ThrowIfCancellationRequested();
            using var snapshot = new MemoryStream(buffer, 0, size, writable: false);
            var verified = new FileDownloadResponse
            {
                Stream = snapshot,
                ContentLength = size,
                ContentType = file.ContentType,
                FileName = file.FileName
            };
            await ManagedFileResponse.SendAsync(context, new ManagedFileDownload(verified, null, true),
                context.RequestAborted).ConfigureAwait(false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }
}
