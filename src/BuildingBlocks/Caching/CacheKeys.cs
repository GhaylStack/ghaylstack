using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace GhaylStack.Framework.Caching;

/// <summary>Persisted cache addresses shared by readers and invalidators.</summary>
public static class CacheKeys
{
    public const string DefaultTheme = "theme:default";

    /// <summary>Legacy address for eviction during upgrades. Never use it to authorize.</summary>
    public static string UserPermissions(string userId) => "perm:u:" + userId;

    /// <summary>Use the subject's server-resolved home tenant, independent of any data scope.</summary>
    public static string UserPermissions(string tenantId, string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);

        // Lengths are UTF-16 code units. A separator in either identifier is ordinary data.
        return string.Create(CultureInfo.InvariantCulture, $"perm:v2:{tenantId.Length}:{tenantId}:{userId.Length}:{userId}");
    }

    public static string TenantTheme(string tenantId) => "theme:t:" + tenantId;

    public static string IdempotencyEntry(string tenantId, string key) => $"idem:t:{tenantId}:{key}";

    public static string ImpersonationGrantStatus(string jti) => "impgrant:" + jti;

    [SuppressMessage("Design", "CA1034", Justification = "CacheKeys.Tags is a published nested type used by consumers.")]
    public static class Tags
    {
        public const string Permissions = "permissions";
        public const string Themes = "themes";
        public const string Idempotency = "idempotency";

        public static string Tenant(string tenantId) => "tenant:" + tenantId;

        public static string User(string userId) => "user:" + userId;
    }
}
