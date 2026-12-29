using System.Runtime.InteropServices;
using System.Security.Cryptography;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.AspNetCore.DataProtection;

namespace GhaylStack.Modules.Multitenancy.Services;

/// <summary>
/// A process-local handoff to the initializer. The key lives only as long as
/// this singleton. Neither a job argument nor a shared key ring is needed.
/// </summary>
internal sealed class TenantInitialPasswordBuffer : ITenantInitialPasswordBuffer
{
    private readonly IDataProtector _protector = new EphemeralDataProtectionProvider()
        .CreateProtector("GhaylStack.Multitenancy.InitialPassword.v1");
    private readonly Lock _gate = new();
    private readonly Dictionary<string, byte[]> _pending = new(StringComparer.OrdinalIgnoreCase);

    public void Store(string tenantId, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);

        // Copy the UTF-16 code units exactly, including significant whitespace.
        // Only publish a replacement after protection has succeeded.
        var clear = MemoryMarshal.AsBytes(password.AsSpan()).ToArray();
        byte[] protectedValue;
        try
        {
            protectedValue = ForTenant(tenantId).Protect(clear);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clear);
        }

        lock (_gate)
        {
            _pending.TryGetValue(tenantId, out var previous);
            _pending[tenantId] = protectedValue;
            if (previous is not null)
            {
                CryptographicOperations.ZeroMemory(previous);
            }
        }
    }

    public string? TryConsume(string tenantId)
    {
        lock (_gate)
        {
            if (!_pending.TryGetValue(tenantId, out var protectedValue))
            {
                return null;
            }

            // Keep the entry until recovery succeeds. A concurrent replacement
            // cannot be removed by the consumer of the previous generation.
            var clear = ForTenant(tenantId).Unprotect(protectedValue);
            try
            {
                var password = new string(MemoryMarshal.Cast<byte, char>(clear.AsSpan()));
                _pending.Remove(tenantId);
                CryptographicOperations.ZeroMemory(protectedValue);
                return password;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(clear);
            }
        }
    }

    private IDataProtector ForTenant(string tenantId) => _protector.CreateProtector(tenantId.ToUpperInvariant());
}
