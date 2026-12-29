using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Notifications.Contracts.v1.Commands;
using GhaylStack.Modules.Notifications.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Notifications.Features.v1.MarkAllNotificationsRead;

public sealed class MarkAllNotificationsReadCommandHandler(
    NotificationsDbContext db,
    ICurrentUser currentUser) : ICommandHandler<MarkAllNotificationsReadCommand, int>
{
    public async ValueTask<int> Handle(
        MarkAllNotificationsReadCommand cmd,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var owner = currentUser.GetUserId();
        if (owner == Guid.Empty)
        {
            throw new UnauthorizedException("no current user").Localized("Error.NoCurrentUser");
        }

        var userId = owner.ToString("D");
        var readAt = DateTime.UtcNow;
        return await db.Notifications
            .Where(item => item.UserId == userId && item.ReadAtUtc == null)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.ReadAtUtc, readAt), cancellationToken)
            .ConfigureAwait(false);
    }
}
