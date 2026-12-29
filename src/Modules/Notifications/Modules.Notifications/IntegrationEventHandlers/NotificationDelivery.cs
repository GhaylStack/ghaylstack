using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Notifications.Data;
using GhaylStack.Modules.Notifications.Domain;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Notifications.IntegrationEventHandlers;

internal static class NotificationDelivery
{
    internal static async Task DeliverAsync(NotificationsDbContext db, IHubContext<AppHub> hub, string? tenantId, Notification item, CancellationToken ct, GhaylStack.Modules.Identity.Contracts.Services.IMobileNotificationDelivery? push = null)
    {
        if (tenantId is null || db.TenantInfo?.Id != tenantId)
            throw new InvalidOperationException("Notification tenant mismatch.");

        await using var tx = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
        string key = item.Id.ToString();
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 910))", ct).ConfigureAwait(false);
        if (await db.Notifications.AnyAsync(n => n.Id == item.Id, ct).ConfigureAwait(false)) return;
        db.Notifications.Add(item);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        await tx.CommitAsync(ct).ConfigureAwait(false);
        await hub.Clients.Group(RealtimeGroups.User(tenantId, item.UserId)).SendAsync("NotificationCreated", new
        {
            id = item.Id, type = item.Type, title = item.Title, body = item.Body, link = item.Link,
            source = item.Source, createdAtUtc = item.CreatedAtUtc
        }, ct).ConfigureAwait(false);
        if (push is not null) await push.NotifyAsync(tenantId, item.UserId, ct).ConfigureAwait(false);
    }
}
