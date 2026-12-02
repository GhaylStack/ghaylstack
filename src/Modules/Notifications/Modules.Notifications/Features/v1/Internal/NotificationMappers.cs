using GhaylStack.Modules.Notifications.Contracts.v1.DTOs;
using GhaylStack.Modules.Notifications.Domain;

namespace GhaylStack.Modules.Notifications.Features.v1.Internal;

internal static class NotificationMappers
{
    public static NotificationDto ToDto(this Notification n) =>
        new(n.Id, n.Type, n.Title, n.Body, n.Link, n.Source, n.MetadataJson, n.ReadAtUtc, n.CreatedAtUtc);
}
