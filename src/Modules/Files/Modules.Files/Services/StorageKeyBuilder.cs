using System.Globalization;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;

namespace GhaylStack.Modules.Files.Services;

public static class StorageKeyBuilder
{
    private const string PublicRoot = "public/";
    private const string PrivateRoot = "private/";

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1308",
        Justification = "Lowercase owner segments are part of the persisted storage format.")]
    public static string Build(string tenantId, string ownerType, Guid fileAssetId, string fileName,
        DateTimeOffset now, Visibility visibility)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerType);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        var owner = ownerType.ToLowerInvariant();
        return string.Create(CultureInfo.InvariantCulture,
            $"{Root(visibility)}tenants/{tenantId}/{owner}/{now:yyyy}/{now:MM}/{fileAssetId:N}/{Sanitize(fileName)}");
    }

    public static string ForVisibility(string storageKey, Visibility visibility)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageKey);
        var offset = 0;
        if (storageKey.StartsWith(PublicRoot, StringComparison.Ordinal))
        {
            offset = PublicRoot.Length;
        }
        else if (storageKey.StartsWith(PrivateRoot, StringComparison.Ordinal))
        {
            offset = PrivateRoot.Length;
        }

        return string.Concat(Root(visibility), storageKey.AsSpan(offset));
    }

    public static bool IsUnderVisibilityRoot(string storageKey, Visibility visibility)
    {
        ArgumentNullException.ThrowIfNull(storageKey);
        return storageKey.StartsWith(Root(visibility), StringComparison.Ordinal);
    }

    public static string Sanitize(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        return string.Create(fileName.Length, fileName, static (result, source) =>
        {
            for (var i = 0; i < source.Length; i++)
            {
                var character = source[i];
                result[i] = char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_' ? character : '_';
            }
        });
    }

    private static string Root(Visibility visibility) => visibility switch
    {
        Visibility.Public => PublicRoot,
        Visibility.Private => PrivateRoot,
        _ => throw new ArgumentOutOfRangeException(nameof(visibility), visibility, "Unknown visibility.")
    };
}
