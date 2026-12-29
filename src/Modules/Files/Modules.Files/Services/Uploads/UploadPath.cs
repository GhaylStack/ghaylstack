using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Services.Delivery;
using Microsoft.AspNetCore.StaticFiles;

namespace GhaylStack.Modules.Files.Services.Uploads;

internal sealed record UploadPath(string Tenant, Guid Id, string Source, string Suffix, long Maximum, bool Legacy)
{
    private const int KeyLimit = 512;
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();

    internal static string MediaType(string key) =>
        ContentTypes.TryGetContentType(key, out var value) ? value : "application/octet-stream";

    private static string CategoryId(string category) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(category.ToUpperInvariant())));

    internal static string Pending(string tenant, string owner, Guid id, string name, DateTimeOffset now,
        Visibility visibility, long maximum, string category)
    {
        var canonical = StorageKeyBuilder.Build(tenant, owner, id, name, now, visibility);
        if (ManagedFilePath.ForGrant(canonical) is not { } path || path.TenantId != tenant || path.FileId != id ||
            !owner.Equals(path.OwnerType, StringComparison.OrdinalIgnoreCase) || path.FileName != name)
        {
            throw UploadBoundary.Denied();
        }

        var suffix = canonical[(canonical.IndexOf('/', StringComparison.Ordinal) + 1)..];
        var tail = suffix[("tenants/".Length + tenant.Length + 1)..];
        var key = string.Create(CultureInfo.InvariantCulture,
            $"staging/tenants/{tenant}/pending/{maximum}/{CategoryId(category)}/{tail}");
        return key.Length <= KeyLimit ? key : throw UploadBoundary.Denied();
    }

    internal static UploadPath Parse(FileAsset asset, string tenant, FilesOptions options)
    {
        var key = asset.StorageKey;
        if (string.IsNullOrEmpty(key) || key.Length > KeyLimit)
        {
            throw UploadBoundary.Denied();
        }

        var extension = Path.GetExtension(asset.FileName);
        var matches = options.Categories.Where(entry =>
            entry.Value.AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase));
        var legacy = !key.StartsWith("staging/", StringComparison.Ordinal);
        string canonical;
        long maximum;
        if (legacy)
        {
            // Historical rows did not persist their category. Enforce the smallest applicable current ceiling.
            maximum = matches.Select(entry => entry.Value.MaxBytes).DefaultIfEmpty().Min();
            canonical = key;
        }
        else
        {
            var parts = key.Split('/');
            if (parts.Length != 11 || parts[1] != "tenants" || parts[2] != tenant || parts[3] != "pending" ||
                !long.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out var issued) ||
                issued <= 0 || issued.ToString(CultureInfo.InvariantCulture) != parts[4])
            {
                throw UploadBoundary.Denied();
            }

            var category = matches.SingleOrDefault(entry => CategoryId(entry.Key) == parts[5]).Value;
            maximum = Math.Min(issued, category?.MaxBytes ?? 0);
            canonical = $"tenants/{tenant}/{string.Join('/', parts, 6, 5)}";
        }

        var path = ManagedFilePath.ForGrant(canonical);
        if (maximum <= 0 || path is null || path.TenantId != tenant || path.FileId != asset.Id ||
            path.FileName != asset.FileName || !path.OwnerType.Equals(asset.OwnerType, StringComparison.OrdinalIgnoreCase))
        {
            throw UploadBoundary.Denied();
        }

        var suffix = canonical.StartsWith("tenants/", StringComparison.Ordinal) ? canonical :
            canonical[(canonical.IndexOf('/', StringComparison.Ordinal) + 1)..];
        return new UploadPath(tenant, asset.Id, key, suffix, maximum, legacy);
    }

    internal string Candidate(Guid operation) =>
        $"staging/tenants/{Tenant}/snapshots/{Id:N}/{operation:N}/{Path.GetFileName(Suffix)}";

    internal string Receipt => $"staging/tenants/{Tenant}/snapshots/{Id:N}/{Id:N}/receipt.json";

    internal string Destination(Visibility visibility, Guid operation)
    {
        var root = visibility == Visibility.Public ? "public/" : "private/";
        if (!Legacy)
        {
            return root + Suffix;
        }

        // Both visibility roots must remain unreachable by an old PUT, even after a later move.
        var parent = Suffix[..(Suffix.LastIndexOf('/', StringComparison.Ordinal) + 1)];
        var name = Path.GetFileName(Suffix);
        var protectedName = $"{operation:N}_{name}";
        if (protectedName.Length > 255 || root.Length + parent.Length + protectedName.Length > KeyLimit)
        {
            protectedName = $"{operation:N}{Path.GetExtension(name)}";
        }

        var target = root + parent + protectedName;
        if (target.Length > KeyLimit || protectedName.Length > 255 || protectedName == name)
        {
            throw UploadBoundary.Denied();
        }

        return target;
    }
}
