using GhaylStack.Framework.Eventing.Inbox;
using Microsoft.EntityFrameworkCore;
using Shouldly;
using Xunit;

namespace Framework.Tests.Eventing;

public class EfCoreInboxStoreTests
{
    private const string FirstHandler = "HandlerA";

    [Fact]
    public async Task MarkProcessedAsync_Then_HasProcessedAsync_Returns_True()
    {
        await using var db = EventingTestContext.CreateSqlite();
        var inbox = new EfCoreInboxStore(db, TimeProvider.System);
        var id = Guid.CreateVersion7();

        var initial = await inbox.HasProcessedAsync(id, FirstHandler, CancellationToken.None);
        initial.ShouldBeFalse();

        await MarkAsync(inbox, id);
        var recorded = await inbox.HasProcessedAsync(id, FirstHandler, CancellationToken.None);
        recorded.ShouldBeTrue();
    }

    [Fact]
    public async Task Dedup_Key_Is_Per_Handler()
    {
        await using var db = EventingTestContext.CreateSqlite();
        var inbox = new EfCoreInboxStore(db, TimeProvider.System);
        var id = Guid.CreateVersion7();

        await MarkAsync(inbox, id);
        var processedByOtherHandler = await inbox.HasProcessedAsync(id, "HandlerB", CancellationToken.None);
        processedByOtherHandler.ShouldBeFalse();
    }

    [Fact]
    public async Task MarkProcessedAsync_Is_Idempotent()
    {
        await using var db = EventingTestContext.CreateSqlite();
        var inbox = new EfCoreInboxStore(db, TimeProvider.System);
        var id = Guid.CreateVersion7();

        await MarkAsync(inbox, id);
        await MarkAsync(inbox, id);

        var persistedCount = await db.InboxMessages.CountAsync(CancellationToken.None);
        persistedCount.ShouldBe(1);
    }

    private static async Task MarkAsync(EfCoreInboxStore inbox, Guid id) =>
        await inbox.MarkProcessedAsync(id, FirstHandler, "acme", "SomeEvent", CancellationToken.None);
}
