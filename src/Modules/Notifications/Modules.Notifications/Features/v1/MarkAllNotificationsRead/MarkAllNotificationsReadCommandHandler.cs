using System;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Modules.Notifications.Contracts.v1.Commands;
using GhaylStack.Modules.Notifications.Data;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Notifications.Features.v1.MarkAllNotificationsRead;

public sealed class MarkAllNotificationsReadCommandHandler(NotificationsDbContext db, ICurrentUser currentUser)
    : ICommandHandler<MarkAllNotificationsReadCommand, int>
{
    public async ValueTask<int> Handle(MarkAllNotificationsReadCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);

        var unread = UnreadInbox.ForCurrentUser(db, currentUser);
        DateTime readAtUtc = DateTime.UtcNow;

        // Evaluate eligibility at write time so a competing acknowledgment keeps its timestamp.
        return await unread.ExecuteUpdateAsync(
                setters => setters.SetProperty(item => item.ReadAtUtc, readAtUtc),
                cancellationToken)
            .ConfigureAwait(false);
    }
}
