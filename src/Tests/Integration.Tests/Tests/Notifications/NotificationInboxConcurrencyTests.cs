using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Notifications.Contracts.v1.Commands;
using GhaylStack.Modules.Notifications.Contracts.v1.DTOs;
using GhaylStack.Modules.Notifications.Contracts.v1.Queries;
using GhaylStack.Modules.Notifications.Data;
using GhaylStack.Modules.Notifications.Domain;
using Integration.Tests.Infrastructure;
using Mediator;
using Npgsql;

namespace Integration.Tests.Tests.Notifications;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class NotificationInboxConcurrencyTests(GhaylWebApplicationFactory factory)
{
    [Fact]
    public async Task ConcurrentReadAllCountsEachUnreadRowOnceAndPreservesOtherInboxes()
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var ct = deadline.Token;
        var owner = Guid.NewGuid().ToString("D");
        var previous = Create(owner);
        previous.MarkRead();
        Notification[] unread = [Create(owner), Create(owner), Create(owner)];
        var otherOwner = Create(Guid.NewGuid().ToString("D"));
        var otherTenant = Create(owner);

        // Both tenants share the fixture database and deliberately reuse the same owner ID.
        await InNewTenantAsync([otherTenant], async () =>
        {
            await InNewTenantAsync([previous, .. unread, otherOwner], async () =>
            {
                await RaceAsync(previous, unread, ct);
                await AssertStillUnreadAsync(otherOwner, ct);
            }, ct);
            await AssertStillUnreadAsync(otherTenant, ct);
        }, ct);
    }

    private async Task RaceAsync(Notification previous, Notification[] unread, CancellationToken ct)
    {
        await using var firstScope = factory.Services.CreateAsyncScope();
        await using var secondScope = factory.Services.CreateAsyncScope();
        var first = Inbox(firstScope.ServiceProvider, previous.UserId);
        var second = Inbox(secondScope.ServiceProvider, previous.UserId);
        var firstDb = firstScope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        var secondDb = secondScope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        Assert.NotSame(firstDb, secondDb);
        await firstDb.Database.OpenConnectionAsync(ct);
        await secondDb.Database.OpenConnectionAsync(ct);
        var firstPid = ((NpgsqlConnection)firstDb.Database.GetDbConnection()).ProcessID;
        var secondPid = ((NpgsqlConnection)secondDb.Database.GetDbConnection()).ProcessID;
        Assert.NotEqual(firstPid, secondPid);

        var before = await SnapshotAsync(first, ct);
        Assert.Equal(unread.Select(n => n.Id).Order(), before.Where(n => n.ReadAtUtc is null).Select(n => n.Id));
        var original = Assert.Single(before, n => n.ReadAtUtc is not null);
        Assert.Equal(previous.Id, original.Id);
        Assert.Equal(unread.Length, await first.Send(new GetUnreadCountQuery(), ct));

        Task<int>? pending = null;
        int changed;
        int competing = 0;
        NotificationDto[] stamped;
        try
        {
            await using var transaction = await firstDb.Database.BeginTransactionAsync(ct);
            changed = await first.Send(new MarkAllNotificationsReadCommand(), ct);
            stamped = await SnapshotAsync(first, ct);
            Assert.Equal(0, await first.Send(new GetUnreadCountQuery(), ct));
            Assert.Equal(unread.Length, await second.Send(new GetUnreadCountQuery(), ct));
            Assert.Equal(before, await SnapshotAsync(second, ct));

            // Hold the first write uncommitted until PostgreSQL confirms this exact pair contends.
            pending = second.Send(new MarkAllNotificationsReadCommand(), ct).AsTask();
            Assert.True(await WaitForContentionAsync(firstDb, secondPid, pending, ct),
                "The competing writer never waited for the first transaction.");
            await transaction.CommitAsync(ct);
        }
        finally
        {
            // Commit or dispose the transaction before draining the second scope, even on failure.
            if (pending is not null) competing = await pending;
        }

        Assert.Equal(unread.Length, changed + competing);
        Assert.Equal(0, competing);
        Assert.Equal(before.Select(n => n.Id), stamped.Select(n => n.Id));
        Assert.All(stamped, n => Assert.NotNull(n.ReadAtUtc));
        Assert.Equal(original, stamped.Single(n => n.Id == previous.Id));
        Assert.Equal(stamped, await SnapshotAsync(second, ct));
        Assert.Equal(0, await second.Send(new GetUnreadCountQuery(), ct));

        await using var retryScope = factory.Services.CreateAsyncScope();
        var retry = Inbox(retryScope.ServiceProvider, previous.UserId);
        Assert.Equal(0, await retry.Send(new MarkAllNotificationsReadCommand(), ct));
        Assert.Equal(0, await retry.Send(new GetUnreadCountQuery(), ct));
        Assert.Equal(stamped, await SnapshotAsync(retry, ct));
    }

    private static async Task<bool> WaitForContentionAsync(
        NotificationsDbContext firstDb, int secondPid, Task pending, CancellationToken ct)
    {
        var blocked = firstDb.Database.SqlQuery<bool>(
            $"SELECT pg_backend_pid() = ANY(pg_blocking_pids({secondPid})) AS \"Value\"");
        while (!pending.IsCompleted)
        {
            if (await blocked.SingleAsync(ct)) return true;
        }
        return false;
    }

    private async Task AssertStillUnreadAsync(Notification expected, CancellationToken ct)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var inbox = Inbox(scope.ServiceProvider, expected.UserId);
        Assert.Equal(1, await inbox.Send(new GetUnreadCountQuery(), ct));
        var actual = Assert.Single(await SnapshotAsync(inbox, ct));
        Assert.Equal(expected.Id, actual.Id);
        Assert.Null(actual.ReadAtUtc);
    }

    private static IMediator Inbox(IServiceProvider services, string owner)
    {
        services.GetRequiredService<ICurrentUserInitializer>().SetCurrentUserId(owner);
        return services.GetRequiredService<IMediator>();
    }

    private static async Task<NotificationDto[]> SnapshotAsync(IMediator inbox, CancellationToken ct) =>
        (await inbox.Send(new ListNotificationsQuery(), ct)).OrderBy(n => n.Id).ToArray();

    private static Notification Create(string owner) =>
        Notification.Create(owner, "test.inbox", "Concurrent read", null, null, "Tests", null);

    private async Task InNewTenantAsync(Notification[] rows, Func<Task> verify, CancellationToken ct)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        var previous = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>().MultiTenantContext;
        var id = Guid.NewGuid().ToString("N");
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(new AppTenantInfo(id, id));
            var db = services.GetRequiredService<NotificationsDbContext>();
            await WithRowsAsync(db, rows, verify, ct);
        }
        finally
        {
            setter.MultiTenantContext = previous;
        }
    }

    private static async Task WithRowsAsync(
        NotificationsDbContext db, Notification[] rows, Func<Task> verify, CancellationToken ct)
    {
        var ids = rows.Select(n => n.Id).ToArray();
        db.Notifications.AddRange(rows);
        await db.SaveChangesAsync(ct);
        try
        {
            await verify();
        }
        finally
        {
            await db.Notifications.Where(n => ids.Contains(n.Id)).ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        }
    }
}
