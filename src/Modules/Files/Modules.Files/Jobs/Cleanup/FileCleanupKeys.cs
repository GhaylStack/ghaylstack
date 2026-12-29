using GhaylStack.Framework.Storage;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;

namespace GhaylStack.Modules.Files.Jobs.Cleanup;

/// <summary>Validate raw logical keys against persisted owner and asset identity before any provider call.</summary>
internal static class FileCleanupKeys
{
    internal static bool TryAsset(string key, string tenant, Guid id, string owner, out string suffix)
    {
        suffix = string.Empty;
        if (string.IsNullOrWhiteSpace(key) || id == Guid.Empty || string.IsNullOrWhiteSpace(owner))
        {
            return false;
        }

        var rooted = key.StartsWith("tenants/", StringComparison.Ordinal) ? "private/" + key : key;
        if (!ManagedUploadKeys.IsFinal(rooted, tenant))
        {
            return false;
        }

        var parts = rooted.Split('/');
        if (!parts[3].Equals(owner, StringComparison.OrdinalIgnoreCase) || parts[6] != id.ToString("N"))
        {
            return false;
        }

        suffix = rooted[(rooted.IndexOf('/', StringComparison.Ordinal) + 1)..];
        return true;
    }

    internal static bool TryPending(string key, string tenant, Guid id, string owner, out string suffix)
    {
        suffix = string.Empty;
        if (!ManagedUploadKeys.IsStaging(key, tenant) || ManagedUploadKeys.IsSnapshot(key, tenant))
        {
            return false;
        }

        var parts = key.Split('/');
        if (!parts[6].Equals(owner, StringComparison.OrdinalIgnoreCase) || parts[9] != id.ToString("N"))
        {
            return false;
        }

        suffix = $"tenants/{tenant}/{string.Join('/', parts, 6, 5)}";
        return true;
    }

    internal static bool IsCurrent(FileAsset row, string tenant)
    {
        if (row.Id == Guid.Empty || string.IsNullOrWhiteSpace(row.OwnerType) ||
            Path.GetFileName(row.StorageKey) != row.FileName)
        {
            return false;
        }

        if (row.Status == FileAssetStatus.PendingUpload &&
            TryPending(row.StorageKey, tenant, row.Id, row.OwnerType, out _))
        {
            return true;
        }

        return TryAsset(row.StorageKey, tenant, row.Id, row.OwnerType, out _);
    }

    internal static bool UnderRoot(string key, Visibility visibility) => visibility switch
    {
        Visibility.Public => key.StartsWith("public/", StringComparison.Ordinal),
        Visibility.Private => key.StartsWith("private/", StringComparison.Ordinal),
        _ => false
    };
}
