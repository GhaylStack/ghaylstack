using System.Security.Cryptography;
using System.Text;

namespace GhaylStack.Modules.Webhooks.Services;

public static class WebhookPayloadSigner
{
    public static string Sign(string payload, string secret)
    {
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(secret);
        var key = Encoding.UTF8.GetBytes(secret);
        try
        {
            var digest = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(payload));
            return "sha256=" + Convert.ToHexStringLower(digest);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}
