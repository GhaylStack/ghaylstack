using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace GhaylStack.Framework.Web.Realtime;

/// <summary>Shared audience names for the hub and producers with a verified tenant scope.</summary>
public static class RealtimeGroups
{
    public static string User(string tenantId, Guid userId) => User(tenantId, userId.ToString("D"));

    public static string User(string tenantId, string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return string.Create(CultureInfo.InvariantCulture, $"user:{tenantId.Length}:{tenantId}:{userId}");
    }

    public static string Channel(string tenantId, Guid channelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return string.Create(CultureInfo.InvariantCulture, $"channel:{tenantId.Length}:{tenantId}:{channelId:D}");
    }

    internal static string Tenant(string tenantId) => "tenant:" + tenantId;

    internal static string Digest(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
