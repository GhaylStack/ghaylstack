using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;

namespace GhaylStack.Modules.Files.Contracts.Events;

/// <summary>Notify projections of a committed object move. Consumers must verify the current asset first.</summary>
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
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1055",
        Justification = "Projection consumers also store plain keys and relative paths.")]
    public string? ResolveUrl(string? currentUrl) =>
        RewriteUrl(currentUrl) is { } rewritten ? NewPublicUrl ?? rewritten : null;

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1055",
        Justification = "The exact stored prefix must survive without URI normalization.")]
    public string? RewriteUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrEmpty(OldStorageKey) ||
            !url.EndsWith(OldStorageKey, StringComparison.Ordinal))
        {
            return null;
        }

        var start = url.Length - OldStorageKey.Length;
        return start == 0 || url[start - 1] == '/'
            ? string.Concat(url.AsSpan(0, start), NewStorageKey) : null;
    }
}
