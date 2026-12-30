using GhaylStack.Modules.Notifications.Contracts.v1.DTOs;
using GhaylStack.Modules.Notifications.Domain;

namespace GhaylStack.Modules.Notifications.Features.v1.Internal;

internal static class NotificationMappers
{
    public static NotificationDto ToDto(this Notification n)
    {
        ArgumentNullException.ThrowIfNull(n);
        return new NotificationDto(
            n.Id,
            n.Type,
            n.Title,
            n.Body,
            LocalLink(n.Link),
            n.Source,
            n.MetadataJson,
            n.ReadAtUtc,
            n.CreatedAtUtc);
    }

    // Historical rows may contain links supplied by other modules.
    private static string? LocalLink(string? link)
    {
        if (string.IsNullOrEmpty(link) || link[0] != '/' || link.Contains('\\', StringComparison.Ordinal) || link.Any(char.IsControl))
        {
            return null;
        }

        var decoded = Uri.UnescapeDataString(link);
        return decoded.StartsWith("//", StringComparison.Ordinal) ||
            decoded.Contains('\\', StringComparison.Ordinal) || decoded.Any(char.IsControl)
            ? null
            : link;
    }
}
