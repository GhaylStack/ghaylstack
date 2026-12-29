using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Services;
using GhaylStack.Modules.Files.Services.Delivery;

namespace GhaylStack.Modules.Files.Features.v1.Internal;

internal static class FileAssetMapper
{
    public static FileAssetDto ToDto(this FileAsset f, string? publicUrl = null)
    {
        ArgumentNullException.ThrowIfNull(f);
        return Map(f, publicUrl is not null && PublicPath(f) is not null ? publicUrl : null);
    }

    internal static FileAssetDto Project(FileAsset file, string tenant, IStorageService storage)
    {
        var link = PublicPath(file) is { } path && path.TenantId == tenant ? storage.BuildPublicUrl(path.Key) : null;
        return Map(file, link);
    }

    private static FileAssetDto Map(FileAsset f, string? candidate)
    {
        var link = candidate is not null && IsPublicReference(candidate, f.StorageKey) ? candidate : null;
        return new FileAssetDto(f.Id, f.OwnerType, f.OwnerId, f.OriginalFileName, f.ContentType, f.SizeBytes,
            f.Visibility, f.Status, (int)f.ScanStatus, f.CreatedAtUtc, link, f.CreatedByUserId, f.DeletedOnUtc, f.DeletedBy);
    }

    private static ManagedFilePath? PublicPath(FileAsset file) =>
        file is { Visibility: Visibility.Public, Status: FileAssetStatus.Available, ScanStatus: ScanStatus.Clean,
            IsDeleted: false, DeletedOnUtc: null, SizeBytes: > 0 } &&
        StorageKeyBuilder.IsUnderVisibilityRoot(file.StorageKey, Visibility.Public) &&
        ManagedFilePath.ForGrant(file.StorageKey) is { OwnerType: "User" or "MyFiles" or "Product" } path &&
        path.FileId == file.Id && path.FileName == file.FileName &&
        path.OwnerType.Equals(file.OwnerType, StringComparison.OrdinalIgnoreCase) &&
        ManagedFileReader.AllowedType(path.FileName, file.ContentType) ? path : null;

    internal static bool IsPublicReference(string value, string key)
    {
        if (value.Length > 4096 || !value.EndsWith("/" + key, StringComparison.Ordinal) ||
            value.Any(c => c is '?' or '#' or '\\' or '%' or '@' || char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return false;
        }

        var path = value;
        if (!value.StartsWith('/', StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
                (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) ||
                value.IndexOf('/', uri.Scheme.Length + 3, StringComparison.Ordinal) != value.Length - uri.AbsolutePath.Length ||
                !value.EndsWith(uri.AbsolutePath, StringComparison.Ordinal))
            {
                return false;
            }

            path = uri.AbsolutePath;
        }

        var prefixLength = path.Length - key.Length - 1;
        return prefixLength == 0 || (prefixLength > 0 && !path.Contains("//", StringComparison.Ordinal) &&
            ManagedFilePath.ValidPrefix(path[..prefixLength]));
    }
}
