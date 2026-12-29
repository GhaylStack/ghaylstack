using System.Globalization;
using GhaylStack.Framework.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace GhaylStack.Modules.Files.Services.Delivery;

internal sealed record ManagedFilePath(string Key, string TenantId, Guid FileId, string OwnerType, string FileName)
{
    internal static bool ValidPrefix(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        var prefix = NormalizePrefix(value);
        return !value.Contains("//", StringComparison.Ordinal) &&
            prefix is { Length: > 0 and <= 512 } && prefix.Split('/').All(p =>
            SafeSegment(p) && !ReservedRoot(p) && !IsTenantSegment(p));
    }

    internal static string NormalizePrefix(string? value) => value?.Trim().Trim('/') ?? string.Empty;

    // Return false only for unrelated paths. Invalid managed requests are terminal, including
    // spellings the HTTP server or a case-insensitive filesystem might have normalized.
    internal static bool Match(HttpRequest request, string prefix, out ManagedFilePath? file, out string? brandKey)
    {
        file = null;
        brandKey = null;
        var path = request.PathBase.Add(request.Path).Value ?? string.Empty;
        var raw = request.HttpContext.Features.Get<IHttpRequestFeature>()?.RawTarget;
        var question = raw?.IndexOf('?', StringComparison.Ordinal) ?? -1;
        var target = question < 0 ? raw : raw![..question];
        if (!ReservedPath(path, prefix) && (target is null || target == path || !ReservedPath(target, prefix)))
        {
            return false;
        }

        if (path.Length > 2048 || (!string.IsNullOrEmpty(target) && target != path) ||
            !path.StartsWith('/', StringComparison.Ordinal))
        {
            return true;
        }

        var key = path[1..];
        if (prefix.Length != 0 && key.StartsWith(prefix + "/", StringComparison.Ordinal))
        {
            key = key[(prefix.Length + 1)..];
        }

        if (key.StartsWith(PublicBrandImages.Root, StringComparison.Ordinal))
        {
            brandKey = key;
            return true;
        }

        file = Parse(key);
        return true;
    }

    private static bool ReservedPath(string value, string prefix)
    {
        // Decoding is for denial only. The actual lookup key must match the original spelling.
        var path = value;
        for (var pass = 0; pass < 4 && path.Contains('%', StringComparison.Ordinal); pass++)
        {
            path = Uri.UnescapeDataString(path);
        }

        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            var current = parts[i].TrimEnd(' ', '.');
            // Only the explicitly public root can serve a registered brand image. Keep local
            // root-level uploads on their own path and block alternate roots from static fallback.
            if (i > 0 && current.Equals(StorageUploadKeys.UploadBasePath, StringComparison.OrdinalIgnoreCase) &&
                (ReservedRoot(parts[i - 1].TrimEnd(' ', '.')) ||
                    (prefix.Length != 0 && string.Join('/', parts, 0, i).Equals(prefix, StringComparison.OrdinalIgnoreCase))))
            {
                return true;
            }

            if (!IsTenantSegment(current))
            {
                if (i > 0 && ReservedRoot(parts[i - 1].TrimEnd(' ', '.')) &&
                    current.StartsWith("tenants", StringComparison.OrdinalIgnoreCase) &&
                    current.Length > 7 && current[7] is ':' or ';' or '%')
                {
                    return true;
                }

                continue;
            }

            if (i == 0 || ReservedRoot(parts[i - 1].TrimEnd(' ', '.')) ||
                (prefix.Length > 0 && string.Join('/', parts, 0, i).Equals(prefix, StringComparison.OrdinalIgnoreCase)) ||
                LooksLikeObject(parts, i))
            {
                return true;
            }
        }

        return false;
    }

    private static bool LooksLikeObject(string[] parts, int index) =>
        parts.Length >= index + 7 && Guid.TryParse(parts[index + 5], out _);

    private static bool ReservedRoot(string value) =>
        value.Equals("public", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("private", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("staging", StringComparison.OrdinalIgnoreCase);

    private static bool IsTenantSegment(string value) => value.Equals("tenants", StringComparison.OrdinalIgnoreCase);

    private static bool SafeSegment(string value) =>
        value is { Length: > 0 and <= 255 } && value[^1] != '.' &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    internal static ManagedFilePath? ForGrant(string? key)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 2048)
        {
            return null;
        }

        // A current, authorized row may still have a legacy key or await relocation.
        var canonical = key;
        if (key.StartsWith("private/", StringComparison.Ordinal))
        {
            canonical = "public/" + key[8..];
        }
        else if (key.StartsWith("tenants/", StringComparison.Ordinal))
        {
            canonical = "public/" + key;
        }

        var result = Parse(canonical, authenticated: true);
        return result is null ? null : result with { Key = key };
    }

    private static ManagedFilePath? Parse(string key, bool authenticated = false)
    {
        var parts = key.Split('/');
        if (parts.Length != 8 || parts[0] != "public" || parts[1] != "tenants" ||
            !SafeSegment(parts[2]) || !SafeSegment(parts[7]) || !ValidDate(parts[4], parts[5]) ||
            !Guid.TryParseExact(parts[6], "N", out var fileId) || fileId == Guid.Empty ||
            parts[6] != fileId.ToString("N"))
        {
            return null;
        }

        var owner = parts[3] switch
        {
            "myfiles" => "MyFiles",
            "product" => "Product",
            "user" => "User",
            "chatchannel" when authenticated => "ChatChannel",
            "ticket" when authenticated => "Ticket",
            "workflowrequest" when authenticated => "WorkflowRequest",
            _ => null
        };
        return owner is null ? null : new ManagedFilePath(key, parts[2], fileId, owner, parts[7]);
    }

    private static bool ValidDate(string year, string month) =>
        year.Length == 4 && year != "0000" && year.All(char.IsAsciiDigit) &&
        month.Length == 2 && int.TryParse(month, NumberStyles.None, CultureInfo.InvariantCulture, out var value) &&
        value is >= 1 and <= 12;
}
