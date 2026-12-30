using System.Globalization;
using GhaylStack.Framework.Storage;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;

namespace GhaylStack.Modules.Files.Services;

public sealed class FileAccessPolicyRegistry
{
    private readonly OrderedDictionary<string, IFileAccessPolicy> _owners = new(StringComparer.OrdinalIgnoreCase);

    public FileAccessPolicyRegistry(IEnumerable<IFileAccessPolicy> policies)
    {
        ArgumentNullException.ThrowIfNull(policies);

        foreach (var policy in policies)
        {
            ArgumentNullException.ThrowIfNull(policy);
            var owner = policy.OwnerType;
            ArgumentException.ThrowIfNullOrWhiteSpace(owner);

            // Replace in place to retain the first registration's position, even when casing changes.
            if (_owners.TryGetValue(owner, out var current) && current.RequiresPrivateFiles && !policy.RequiresPrivateFiles)
            {
                continue;
            }

            _owners[owner] = policy;
        }
    }

    public IFileAccessPolicy? Resolve(string ownerType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerType);
        return _owners.TryGetValue(ownerType, out var policy) ? policy : null;
    }

    internal IFileAccessPolicy? ForGenericListing(string ownerType)
    {
        var policy = string.IsNullOrWhiteSpace(ownerType) ? null : Resolve(ownerType);
        return policy is { RequiresPrivateFiles: false } ? policy : null;
    }

    internal string[] GetPrivateOwners()
    {
        var names = new List<string>();
        foreach (var policy in _owners.Values)
        {
            if (policy.RequiresPrivateFiles)
            {
                names.Add(policy.OwnerType);
            }
        }

        var result = new string[names.Count];
        names.CopyTo(result);
        return result;
    }
}

internal static class FileListing
{
    internal static FileAssetDto Describe(FileAsset file, string? publicUrl = null) =>
        new(
            Id: file.Id,
            OwnerType: file.OwnerType,
            OwnerId: file.OwnerId,
            OriginalFileName: file.OriginalFileName,
            ContentType: file.ContentType,
            SizeBytes: file.SizeBytes,
            Visibility: file.Visibility,
            Status: file.Status,
            ScanStatus: (int)file.ScanStatus,
            CreatedAtUtc: file.CreatedAtUtc,
            PublicUrl: publicUrl,
            CreatedByUserId: file.CreatedByUserId,
            DeletedOnUtc: file.DeletedOnUtc,
            DeletedBy: file.DeletedBy);

    internal static bool MatchesPublicKey(FileAsset file, string tenantId, bool rooted)
    {
        var name = file.FileName;
        var key = file.StorageKey;
        if (string.IsNullOrWhiteSpace(name) || name is "." or ".." || string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        if (!TryReadStorageMonth(key, rooted, out var month))
        {
            return false;
        }

        var canonical = StorageKeyBuilder.Build(tenantId, file.OwnerType, file.Id, name, month, Visibility.Public);
        var start = rooted ? 0 : StorageVisibilityRoot.Public.Length;
        return canonical.AsSpan(start).Equals(key.AsSpan(), StringComparison.Ordinal);
    }

    private static bool TryReadStorageMonth(ReadOnlySpan<char> key, bool rooted, out DateTimeOffset month)
    {
        month = default;
        foreach (var character in key)
        {
            if (character is '\\' or '?' or '#' or '%' || char.IsControl(character))
            {
                return false;
            }
        }

        // An extra slot detects excess components. Empty components count toward the path shape.
        Span<Range> parts = stackalloc Range[9];
        var count = key.Split(parts, '/');
        if (count != (rooted ? 8 : 7))
        {
            return false;
        }

        var period = key[parts[count - 4].Start..parts[count - 3].End];
        return DateTimeOffset.TryParseExact(
            period, "yyyy'/'MM", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out month);
    }
}
