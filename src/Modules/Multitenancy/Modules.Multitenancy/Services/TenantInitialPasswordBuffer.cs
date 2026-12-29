using System.Collections.Concurrent;
using GhaylStack.Framework.Shared.Multitenancy;

namespace GhaylStack.Modules.Multitenancy.Services;

/// <summary>
/// Transfers a provisioning secret to the local initializer. Nothing in the
/// job description or the tenant catalog needs a recoverable password.
/// </summary>
internal sealed class TenantInitialPasswordBuffer : ITenantInitialPasswordBuffer
{
    private readonly ConcurrentDictionary<string, string> _pending = new(StringComparer.OrdinalIgnoreCase);

    public void Store(string tenantId, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        _pending[tenantId] = password;
    }

    public string? TryConsume(string tenantId)
        => _pending.TryRemove(tenantId, out var value) ? value : null;
}
