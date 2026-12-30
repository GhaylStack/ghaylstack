using System.Globalization;
using GhaylStack.Framework.Storage;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;

namespace GhaylStack.Modules.Files.Services;

public sealed class FileAccessPolicyRegistry
{
    private readonly Dictionary<string, IFileAccessPolicy> _owners = new(StringComparer.OrdinalIgnoreCase);

    public FileAccessPolicyRegistry(IEnumerable<IFileAccessPolicy> policies)
    {
        ArgumentNullException.ThrowIfNull(policies);

        foreach (var policy in policies)
        {
            ArgumentNullException.ThrowIfNull(policy);
            var owner = policy.OwnerType;
            ArgumentException.ThrowIfNullOrWhiteSpace(owner);

            // Later registrations may refine a policy, but must preserve any private-only boundary.
            if (!_owners.TryGetValue(owner, out var prior) || !prior.RequiresPrivateFiles || policy.RequiresPrivateFiles)
            {
                _owners[owner] = policy;
            }
        }
    }

    public IFileAccessPolicy? Resolve(string ownerType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerType);
        return _owners.GetValueOrDefault(ownerType);
    }

    internal IFileAccessPolicy? ForGenericListing(string ownerType)
        => !string.IsNullOrWhiteSpace(ownerType) && Resolve(ownerType) is { RequiresPrivateFiles: false } policy
            ? policy
            : null;

    internal string[] GetPrivateOwners()
        => _owners.Values.Where(policy => policy.RequiresPrivateFiles).Select(policy => policy.OwnerType).ToArray();
}

internal static class FileListing
{
    internal static FileAssetDto Describe(FileAsset file, string? publicUrl = null)
        => new(
            file.Id, file.OwnerType, file.OwnerId, file.OriginalFileName, file.ContentType, file.SizeBytes,
            file.Visibility, file.Status, (int)file.ScanStatus, file.CreatedAtUtc, publicUrl,
            file.CreatedByUserId, file.DeletedOnUtc, file.DeletedBy);

    // Reconstruct the expected key using its storage month. Upload and creation may straddle a month.
    internal static bool MatchesPublicKey(FileAsset file, string tenantId, bool rooted)
    {
        if (string.IsNullOrWhiteSpace(file.FileName) || string.IsNullOrWhiteSpace(file.StorageKey)
            || file.StorageKey.AsSpan().IndexOfAny("\\?#%") >= 0 || file.StorageKey.Any(char.IsControl))
        {
            return false;
        }

        var parts = file.StorageKey.Split('/');
        var yearIndex = rooted ? 4 : 3;
        if (parts.Length != yearIndex + 4 || file.FileName is "." or ".."
            || !DateTimeOffset.TryParseExact(
                $"{parts[yearIndex]}/{parts[yearIndex + 1]}", "yyyy/MM",
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var month))
        {
            return false;
        }

        var key = StorageKeyBuilder.Build(tenantId, file.OwnerType, file.Id, file.FileName, month, Visibility.Public);
        var expected = rooted ? key : key[StorageVisibilityRoot.Public.Length..];
        return string.Equals(file.StorageKey, expected, StringComparison.Ordinal);
    }
}
