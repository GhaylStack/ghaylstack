using System.Buffers;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;

namespace GhaylStack.Framework.Storage;

public static class ClientImageUrl
{
    public static bool IsValid(string? value) =>
        value is { Length: > 0 and <= 2048 } &&
        StoragePath.TryParse(value, out _, out var origin, image: true) &&
        (origin is not null || value[0] == '/');
}

/// <summary>
/// Inspect the original path before System.Uri can collapse dot segments. Decode segments
/// individually, rejecting disguised separators and escapes that would need a second pass.
/// </summary>
internal static class StoragePath
{
    private static readonly SearchValues<char> Forbidden = SearchValues.Create("/\\:%?#<>\"|*");

    internal static bool TryParse(string? value, out string key, out Uri? origin, bool image = false)
    {
        key = string.Empty;
        origin = null;
        if (string.IsNullOrWhiteSpace(value) || value.Length != value.Trim().Length ||
            value.Contains('\\', StringComparison.Ordinal) || value.Any(char.IsControl))
        {
            return false;
        }

        var path = value;
        var scheme = value.IndexOf("://", StringComparison.Ordinal);
        if (scheme >= 0 && scheme < value.AsSpan().IndexOf('/') &&
            !TryWebAddress(value, scheme, out origin, out path))
        {
            return false;
        }

        if (origin is not null || image)
        {
            var suffix = path.AsSpan().IndexOfAny('?', '#');
            if (suffix >= 0)
            {
                path = path[..suffix];
            }
        }

        if (path.StartsWith('/', StringComparison.Ordinal))
        {
            path = path[1..];
        }

        if (image && path.Length == 0)
        {
            return true;
        }

        var parts = path.Split('/');
        for (var i = 0; i < parts.Length; i++)
        {
            var part = Uri.UnescapeDataString(parts[i]);
            if (part.Length == 0 || part[^1] is '.' or ' ' ||
                part.AsSpan().IndexOfAny(Forbidden) >= 0 || part.Any(char.IsControl))
            {
                return false;
            }

            parts[i] = part;
        }

        key = string.Join('/', parts);
        return true;
    }

    private static bool TryWebAddress(string value, int scheme, out Uri? origin, out string path)
    {
        path = string.Empty;
        if (!Uri.TryCreate(value, UriKind.Absolute, out origin) ||
            (origin.Scheme != Uri.UriSchemeHttp && origin.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(origin.Host) || origin.UserInfo.Length != 0)
        {
            return false;
        }

        var remainder = value[(scheme + 3)..];
        var boundary = remainder.AsSpan().IndexOfAny('/', '?', '#');
        var authority = boundary < 0 ? remainder : remainder[..boundary];
        if (authority.Length == 0 || authority.AsSpan().IndexOfAny('@', '%') >= 0)
        {
            return false;
        }

        path = boundary < 0 ? string.Empty : remainder[boundary..];
        return true;
    }

    internal static string RootedUrl(string key) => "/" + Escape(key);

    internal static string Escape(string key) => string.Join('/', key.Split('/').Select(Uri.EscapeDataString));

    internal static string? TenantId(IMultiTenantContextAccessor<AppTenantInfo>? context)
    {
        if (context?.MultiTenantContext.TenantInfo is not { } tenant)
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(tenant.Id)
            ? throw new UnauthorizedAccessException("The selected tenant is missing an identifier.")
            : tenant.Id;
    }

    internal static void ValidateContentType(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl) ||
            !Microsoft.Net.Http.Headers.MediaTypeHeaderValue.TryParse(value, out _))
        {
            throw new ArgumentException("A valid content type is required.", nameof(value));
        }
    }

    internal static void RequireTenant(string key, string? tenantId)
    {
        if (!AllowsTenant(key, tenantId))
        {
            throw new UnauthorizedAccessException("The storage key is outside the current tenant.");
        }
    }

    internal static bool AllowsTenant(string key, string? tenantId)
    {
        if (tenantId is null)
        {
            return true;
        }

        var parts = key.Split('/');
        for (var i = 0; i < parts.Length - 1; i++)
        {
            if (parts[i].Equals("tenants", StringComparison.OrdinalIgnoreCase) &&
                !parts[i + 1].Equals(tenantId, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }
}
