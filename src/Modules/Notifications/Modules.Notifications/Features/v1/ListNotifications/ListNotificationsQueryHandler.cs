using System.Collections.ObjectModel;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Notifications.Contracts.v1.Queries;
using GhaylStack.Modules.Notifications.Contracts.v1.DTOs;
using GhaylStack.Modules.Notifications.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Notifications.Features.v1.ListNotifications;

public sealed class ListNotificationsQueryHandler(
    NotificationsDbContext db,
    ICurrentUser currentUser) : IQueryHandler<ListNotificationsQuery, ReadOnlyCollection<NotificationDto>>
{
    public async ValueTask<ReadOnlyCollection<NotificationDto>> Handle(
        ListNotificationsQuery q,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        var owner = currentUser.GetUserId();
        if (owner == Guid.Empty)
        {
            throw new UnauthorizedException("no current user").Localized("Error.NoCurrentUser");
        }

        var userId = owner.ToString("D");
        var inbox = db.Notifications.AsNoTracking().Where(item => item.UserId == userId);
        if (q.UnreadOnly)
        {
            inbox = inbox.Where(item => item.ReadAtUtc == null);
        }

        int size = Math.Clamp(q.PageSize, 1, 200);
        int skip = PaginationExtensions.GetOffset(Math.Max(1, q.Page), size);
        var page = await inbox
            .OrderByDescending(item => item.CreatedAtUtc)
            .Skip(skip)
            .Take(size)
            .Select(item => new NotificationDto(
                item.Id, item.Type, item.Title, item.Body, item.Link,
                item.Source, item.MetadataJson, item.ReadAtUtc, item.CreatedAtUtc))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return page.AsReadOnly();
    }
}
