using System;
using System.Diagnostics.CodeAnalysis;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;

namespace GhaylStack.Modules.Files.Contracts.Events;

public sealed record FileStorageKeyChangedIntegrationEvent(
    Guid Id,
    DateTime OccurredOnUtc,
    string? TenantId,
    string CorrelationId,
    string Source,
    Guid FileAssetId,
    string OwnerType,
    Guid? OwnerId,
    string OldStorageKey,
    string NewStorageKey,
    Visibility Visibility,
    string? NewPublicUrl = null) : IIntegrationEvent
{
    [SuppressMessage("Design", "CA1055", Justification = "The contract returns raw storage keys and preserves the exact spelling of address prefixes.")]
    public string? RewriteUrl(string? url) => Relocate(url, null);

    [SuppressMessage("Design", "CA1055", Justification = "The contract permits a bare key or a verbatim public address, including the empty string.")]
    public string? ResolveUrl(string? currentUrl) => Relocate(currentUrl, NewPublicUrl);

    private string? Relocate(string? address, string? replacement)
    {
        if (string.IsNullOrWhiteSpace(address) || string.IsNullOrEmpty(OldStorageKey))
        {
            return null;
        }

        // Only the final occurrence can identify the object. Keep all earlier text untouched.
        int start = address.Length - OldStorageKey.Length;
        if (start < 0 || (start > 0 && address[start - 1] != '/') ||
            !address.AsSpan(start).SequenceEqual(OldStorageKey.AsSpan()))
        {
            return null;
        }

        return replacement ?? string.Concat(address.AsSpan(0, start), NewStorageKey.AsSpan());
    }
}
