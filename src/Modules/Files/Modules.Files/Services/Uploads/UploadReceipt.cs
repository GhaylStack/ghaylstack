using System.Security.Cryptography;
using System.Text.Json;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;

namespace GhaylStack.Modules.Files.Services.Uploads;

// A receipt is server-only, create-only storage. Its existence does not confer deletion authority.
internal sealed record UploadReceipt(string TenantId, Guid AssetId, Guid Operation, string Source, string Destination,
    DateTimeOffset? UploadDeadline, string Lifecycle, string Digest, string MediaType, long SizeBytes, ScanStatus Verdict)
{
    private const string JsonMedia = "application/json";
    private const int MaxReceiptBytes = 8192;

    internal static UploadReceipt Create(UploadPath path, Guid operation, FileAsset asset, long bytes,
        string digest, ScanStatus verdict)
    {
        var root = verdict == ScanStatus.Clean ? asset.Visibility : Visibility.Private;
        var binding = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            asset.OwnerType, asset.OwnerId, asset.CreatedByUserId, asset.Visibility, asset.FileName,
            asset.OriginalFileName, asset.SizeBytes, asset.UploadDeadline, Created = asset.CreatedAtUtc.Ticks,
            Updated = asset.UpdatedAtUtc?.Ticks, path.Maximum
        }));
        return new UploadReceipt(path.Tenant, asset.Id, operation, path.Source, path.Destination(root, operation),
            asset.UploadDeadline, Convert.ToHexStringLower(binding), digest, asset.ContentType, bytes, verdict);
    }

    internal async Task SaveAsync(UploadPath path, IUploadSnapshotStore snapshots, IStorageService storage,
        CancellationToken token)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(this);
        using var stream = new MemoryStream(payload, writable: false);
        if (payload.Length > MaxReceiptBytes ||
            !await snapshots.TryCreateAsync(path.Receipt, stream, payload.Length, JsonMedia, token).ConfigureAwait(false) ||
            await ReadAsync(path, storage, token).ConfigureAwait(false) != this)
        {
            throw UploadBoundary.Unverified();
        }
    }

    internal static async Task<UploadReceipt?> ReadAsync(UploadPath path, IStorageService storage, CancellationToken token)
    {
        var file = await storage.DownloadAsync(path.Receipt, token).ConfigureAwait(false);
        if (file is null)
        {
            return null;
        }

        await using var lifetime = file.Stream.ConfigureAwait(false);
        if (file.ContentLength is not (> 0 and <= MaxReceiptBytes) || file.FileName != "receipt.json" ||
            !JsonMedia.Equals(file.ContentType, StringComparison.OrdinalIgnoreCase))
        {
            throw UploadBoundary.Unverified();
        }

        var buffer = new byte[(int)file.ContentLength.Value + 1];
        var read = await file.Stream.ReadAtLeastAsync(buffer, buffer.Length, false, token).ConfigureAwait(false);
        if (read != buffer.Length - 1)
        {
            throw UploadBoundary.Unverified();
        }

        try
        {
            var value = JsonSerializer.Deserialize<UploadReceipt>(buffer.AsSpan(0, read));
            if (value is null || value.Operation == Guid.Empty ||
                !buffer.AsSpan(0, read).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(value)))
            {
                throw UploadBoundary.Unverified();
            }

            return value;
        }
        catch (JsonException)
        {
            throw UploadBoundary.Unverified();
        }
    }

    public override string ToString() => nameof(UploadReceipt);
}
