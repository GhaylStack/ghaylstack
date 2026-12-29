using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Notifications.Contracts.v1.Queries;
using GhaylStack.Modules.Notifications.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Notifications.Features.v1.GetUnreadCount;

public sealed class GetUnreadCountQueryHandler(
    NotificationsDbContext db,
    ICurrentUser currentUser) : IQueryHandler<GetUnreadCountQuery, int>
{
    public async ValueTask<int> Handle(
        GetUnreadCountQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var owner = currentUser.GetUserId();
        if (owner == Guid.Empty)
        {
            throw new UnauthorizedException("no current user").Localized("Error.NoCurrentUser");
        }

        var userId = owner.ToString("D");
        return await db.Notifications
            .AsNoTracking()
            .CountAsync(item => item.UserId == userId && item.ReadAtUtc == null, cancellationToken)
            .ConfigureAwait(false);
    }
}
