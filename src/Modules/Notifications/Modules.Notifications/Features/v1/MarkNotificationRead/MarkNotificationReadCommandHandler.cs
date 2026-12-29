using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Notifications.Contracts.v1.Commands;
using GhaylStack.Modules.Notifications.Data;
using GhaylStack.Modules.Notifications.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Notifications.Features.v1.MarkNotificationRead;

public sealed class MarkNotificationReadCommandHandler(
    NotificationsDbContext db,
    ICurrentUser currentUser) : ICommandHandler<MarkNotificationReadCommand, Unit>
{
    public async ValueTask<Unit> Handle(
        MarkNotificationReadCommand cmd,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var owner = currentUser.GetUserId();
        if (owner == Guid.Empty)
        {
            throw new UnauthorizedException("no current user").Localized("Error.NoCurrentUser");
        }

        var userId = owner.ToString("D");
        var target = db.Notifications.Where(item => item.UserId == userId && item.Id == cmd.NotificationId);
        if (!db.Database.IsRelational())
        {
            var notification = await target.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
                ?? throw MissingNotification();
            if (notification.ReadAtUtc is null)
            {
                notification.MarkRead();
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return Unit.Value;
        }

        async Task MarkFirstReadAsync(CancellationToken token)
        {
            // Mark-all may have changed the row since it was tracked. Test unread state at write time.
            var readAt = DateTime.UtcNow;
            int changed = await target.Where(item => item.ReadAtUtc == null)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.ReadAtUtc, readAt), token)
                .ConfigureAwait(false);
            if (changed == 0 && !await target.AnyAsync(token).ConfigureAwait(false))
            {
                throw MissingNotification();
            }

            await db.SaveChangesAsync(token).ConfigureAwait(false);
        }

        if (db.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null)
        {
            await MarkFirstReadAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
                await MarkFirstReadAsync(token).ConfigureAwait(false);
                await transaction.CommitAsync(token).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
        }

        return Unit.Value;
    }

    private static CustomException MissingNotification() =>
        new NotFoundException("Notification not found.")
            .Localized<NotificationsResources>("Notifications.NotificationNotFound");
}
