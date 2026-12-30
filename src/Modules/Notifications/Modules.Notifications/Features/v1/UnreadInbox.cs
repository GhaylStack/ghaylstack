using System;
using System.Linq;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Notifications.Data;
using GhaylStack.Modules.Notifications.Domain;

namespace GhaylStack.Modules.Notifications.Features.v1;

// Both operations compose their terminal command over this tenant-filtered selection.
internal static class UnreadInbox
{
    internal static IQueryable<Notification> ForCurrentUser(NotificationsDbContext db, ICurrentUser currentUser)
    {
        Guid recipient = currentUser.GetUserId();
        if (recipient == Guid.Empty)
        {
            throw new UnauthorizedException("no current user").Localized("Error.NoCurrentUser");
        }

        string owner = recipient.ToString("D");
        return db.Notifications.Where(item => item.UserId == owner && item.ReadAtUtc == null);
    }
}
