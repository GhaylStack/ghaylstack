using System.Security.Cryptography;
using System.Text;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Jobs.Cleanup;
using GhaylStack.Modules.Files.Services.Delivery;
using GhaylStack.Modules.Files.Services.Uploads;

namespace GhaylStack.Modules.Files.Services;

internal enum WriterHistory
{
    Unknown,
    Drained,
    CreateOnly
}

internal static class RelocationPolicy
{
    internal static WriterHistory Classify(FileAsset asset, UploadCleanupOptions? options, DateTimeOffset now,
        bool historicalSource = false)
    {
        if (options is not { CreateOnlyPendingUploads: true, EnforcedSinceUtc: { } cutover,
            MaximumGrantLifetime: { } lifetime, MaximumRequestDuration: { } request, ClockSkewAllowance: { } skew } ||
            cutover == default || cutover > now || lifetime <= TimeSpan.Zero || request <= TimeSpan.Zero ||
            skew < TimeSpan.Zero || asset.CreatedAtUtc == default)
        {
            return WriterHistory.Unknown;
        }

        var created = new DateTimeOffset(DateTime.SpecifyKind(asset.CreatedAtUtc, DateTimeKind.Utc));
        if (created - now > skew)
        {
            return WriterHistory.Unknown;
        }

        if (!historicalSource && created - cutover > skew && !Historical(asset.StorageKey))
        {
            return WriterHistory.CreateOnly;
        }

        // Subtract only elapsed intervals. Historical grants can be followed by long-running writes.
        var elapsed = now - cutover;
        return elapsed > lifetime && elapsed - lifetime > request && elapsed - lifetime - request > skew
            ? WriterHistory.Drained : WriterHistory.Unknown;
    }

    internal static async Task<bool> VerifiedPublicationAsync(IStorageService storage, FileAsset asset, string tenant,
        Visibility previous, DateTime? revision, ReadOnlyMemory<byte> digest, CancellationToken token)
    {
        if (!StorageKeyBuilder.IsUnderVisibilityRoot(asset.StorageKey, previous) ||
            revision is null || revision < asset.CreatedAtUtc || asset.UploadDeadline is not null)
        {
            return false;
        }

        var address = new UploadPath(tenant, asset.Id, string.Empty, string.Empty, 0, false);
        var receipt = await UploadReceipt.ReadAsync(address, storage, token).ConfigureAwait(false);
        if (receipt is null || receipt.Source?.StartsWith("staging/", StringComparison.Ordinal) == false)
        {
            return false;
        }

        if (receipt.Source is null || receipt.TenantId != tenant || receipt.AssetId != asset.Id ||
            receipt.Operation == Guid.Empty || receipt.Operation == asset.Id ||
            receipt.Verdict != ScanStatus.Clean || receipt.SizeBytes != asset.SizeBytes ||
            receipt.MediaType != asset.ContentType || receipt.UploadDeadline is not { } deadline ||
            deadline == default || deadline.UtcTicks < asset.CreatedAtUtc.Ticks ||
            !ManagedUploadKeys.IsStaging(receipt.Source, tenant) || ManagedUploadKeys.IsSnapshot(receipt.Source, tenant) ||
            !DigestText(receipt.Lifecycle) || !DigestText(receipt.Digest) ||
            !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(receipt.Digest), digest.Span))
        {
            throw UploadBoundary.Unverified();
        }

        // A pending-only PUT could never address either visibility root of this exact suffix.
        // The durable row, protected issuance record and independently opened current bytes must agree.
        var parts = receipt.Source.Split('/');
        var suffix = $"tenants/{tenant}/{string.Join('/', parts, 6, 5)}";
        if (receipt.Destination != "public/" + suffix && receipt.Destination != "private/" + suffix ||
            asset.StorageKey != StorageKeyBuilder.ForVisibility(suffix, previous))
        {
            throw UploadBoundary.Unverified();
        }

        return true;
    }

    private static bool DigestText(string? value) => value is { Length: 64 } &&
        value.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

    internal static bool Historical(string key) => key.StartsWith("tenants/", StringComparison.Ordinal);

    internal static ManagedFilePath Parse(string key, string tenant)
    {
        var canonical = Historical(key) ? "public/" + key : key;
        return ManagedUploadKeys.IsFinal(canonical, tenant) && ManagedFilePath.ForGrant(key) is { } path &&
            path.TenantId == tenant ? path : throw new UnauthorizedAccessException("Invalid file placement.");
    }

    internal static ManagedFilePath RequireCurrent(FileAsset asset, string tenant)
    {
        var path = Parse(asset.StorageKey, tenant);
        if (asset.Status != FileAssetStatus.Available || asset.ScanStatus != ScanStatus.Clean ||
            asset.SizeBytes <= 0 || asset.Id != path.FileId || asset.FileName != path.FileName ||
            asset.Visibility is not (Visibility.Public or Visibility.Private) ||
            !path.OwnerType.Equals(asset.OwnerType, StringComparison.OrdinalIgnoreCase) ||
            !ManagedFileReader.AllowedType(path.FileName, asset.ContentType) ||
            (asset.Visibility == Visibility.Public && path.OwnerType is not ("MyFiles" or "User" or "Product")))
        {
            throw UploadBoundary.Unverified();
        }

        return path;
    }

    internal static string Placement(FileAsset file, WriterHistory history, Guid operation)
    {
        var destination = StorageKeyBuilder.ForVisibility(file.StorageKey, file.Visibility);
        if (history != WriterHistory.Unknown)
        {
            return destination;
        }

        // Neither visibility root of the original filename is known to be outside a historical PUT grant.
        var parent = destination[..(destination.LastIndexOf('/', StringComparison.Ordinal) + 1)];
        var name = $"{operation:N}_{file.FileName}";
        if (name.Length > 255 || parent.Length + name.Length > 512)
        {
            name = $"{operation:N}{Path.GetExtension(file.FileName)}";
        }

        return parent + name;
    }

    internal static bool SameLineage(ManagedFilePath previous, ManagedFilePath active)
    {
        if (previous.FileId != active.FileId || previous.TenantId != active.TenantId ||
            previous.OwnerType != active.OwnerType || Parent(previous.Key) != Parent(active.Key))
        {
            return false;
        }

        var name = active.FileName;
        while (name != previous.FileName)
        {
            if (name.Length < 34 || !Guid.TryParseExact(name.AsSpan(0, 32), "N", out var operation) ||
                operation.Version != 4 || name[..32] != operation.ToString("N"))
            {
                return false;
            }

            if (name[32] != '_')
            {
                // Very long names were reduced to the operation ID and original extension.
                return name[32..] == Path.GetExtension(previous.FileName) &&
                    (previous.FileName.Length + 33 > 255 || Parent(active.Key).Length + previous.FileName.Length + 41 > 512);
            }

            name = name[33..];
        }

        return true;
    }

    private static string Parent(string key)
    {
        var start = Historical(key) ? 0 : key.IndexOf('/', StringComparison.Ordinal) + 1;
        return key[start..(key.LastIndexOf('/', StringComparison.Ordinal) + 1)];
    }

    internal static string Fingerprint(string key) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
