using System.Globalization;

namespace GhaylStack.Framework.Storage;

/// <summary>Validates complete logical upload keys without decoding, normalizing or adding a provider prefix.</summary>
public static class ManagedUploadKeys
{
    public static bool IsPending(string key, string tenantId, long maxBytes) =>
        maxBytes > 0 && key is not null && ValidParts(key, tenantId, out var parts) &&
        Pending(parts) && parts[4] == maxBytes.ToString(CultureInfo.InvariantCulture);

    public static bool IsSnapshot(string key, string tenantId) =>
        key is not null && ValidParts(key, tenantId, out var parts) && Snapshot(parts);

    public static bool IsFinal(string key, string tenantId) =>
        key is not null && ValidParts(key, tenantId, out var parts) &&
        parts.Length == 8 && parts[0] is "public" or "private" && AssetSuffix(parts, 3);

    public static bool IsStaging(string key, string tenantId) =>
        key is not null && ValidParts(key, tenantId, out var parts) && (Pending(parts) || Snapshot(parts));

    // A move proof is private staging, outside the public snapshot and pending mutation surfaces.
    internal static bool IsMoveProof(string key, string tenantId) =>
        key is not null && ValidParts(key, tenantId, out var parts) && parts.Length == 7 &&
        parts[0] == "staging" && parts[3] == "retirements" && Identifier(parts[4]) &&
        Identifier(parts[5]) && parts[4] != parts[5] && parts[6] == "proof.json";

    internal static bool IsProtectedStaging(string key, string tenantId) =>
        IsStaging(key, tenantId) || IsMoveProof(key, tenantId);

    private static bool ValidParts(string key, string tenantId, out string[] parts)
    {
        parts = [];
        if (key is not { Length: > 0 and <= 512 } || string.IsNullOrWhiteSpace(tenantId))
        {
            return false;
        }

        parts = key.Split('/');
        return parts.Length is 7 or 8 or 11 && parts[1] == "tenants" && parts[2] == tenantId && parts.All(Safe);
    }

    private static bool Pending(string[] parts) =>
        parts.Length == 11 && parts[0] == "staging" && parts[3] == "pending" &&
        parts[4][0] != '0' && long.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out var maximum) &&
        maximum > 0 && parts[5].Length == 64 && parts[5].All(IsHex) && AssetSuffix(parts, 6);

    private static bool Snapshot(string[] parts)
    {
        if (parts.Length != 7 || parts[0] != "staging" || parts[3] != "snapshots" ||
            !Identifier(parts[4]) || !Identifier(parts[5]))
        {
            return false;
        }

        return parts[4] == parts[5] ? parts[6] == "receipt.json" :
            !parts[6].Equals("receipt.json", StringComparison.OrdinalIgnoreCase);
    }

    private static bool AssetSuffix(string[] parts, int owner) =>
        parts[owner].Length <= 64 && !parts[owner].Any(char.IsAsciiLetterUpper) &&
        parts[owner + 1] is { Length: 4 } year && year != "0000" && year.All(char.IsAsciiDigit) &&
        parts[owner + 2] is { Length: 2 } month &&
        int.TryParse(month, NumberStyles.None, CultureInfo.InvariantCulture, out var m) &&
        m is >= 1 and <= 12 && Identifier(parts[owner + 3]);

    private static bool IsHex(char c) => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f';

    private static bool Identifier(string value) => value.Length == 32 && value.All(IsHex) &&
        Guid.TryParseExact(value, "N", out var id) && id != Guid.Empty;

    private static bool Safe(string part)
    {
        if (part is not { Length: > 0 and <= 255 } || part[^1] == '.' ||
            !part.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
        {
            return false;
        }

        // Reject portable filesystem aliases even when the active store is case-sensitive.
        var stem = part.Split('.', 2)[0].ToUpperInvariant();
        return stem is not ("CON" or "PRN" or "AUX" or "NUL") &&
            !(stem.Length == 4 && stem[..3] is "COM" or "LPT" && stem[3] is >= '0' and <= '9');
    }
}
