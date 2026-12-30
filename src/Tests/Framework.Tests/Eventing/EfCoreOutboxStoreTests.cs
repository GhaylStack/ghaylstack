using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Eventing.Serialization;
using GhaylStack.Framework.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Shouldly;
using Xunit;

namespace Framework.Tests.Eventing;

public class EfCoreOutboxStoreTests
{
    private sealed record SampleEvent(
        Guid Id,
        DateTime OccurredOnUtc,
        string? TenantId,
        string CorrelationId,
        string Source) : IIntegrationEvent;

    [Fact]
    public async Task AddAsync_Persists_Message_With_Event_Identity()
    {
        await using var db = EventingTestContext.CreateSqlite();
        var defaults = Options.Create(new EventingOptions());
        var outbox = new EfCoreOutboxStore(
            db, new JsonEventSerializer(), NullLogger<EfCoreOutboxStore>.Instance,
            TimeProvider.System, defaults, new AmbientDbTransactionRegistry());
        var sample = new SampleEvent(
            Guid.CreateVersion7(),
            new DateTime(2026, 8, 6, 12, 0, 0, DateTimeKind.Utc),
            TenantId: "acme",
            CorrelationId: "corr-1",
            Source: "Tests");

        await outbox.AddAsync(sample, CancellationToken.None);

        // Read the stored values even if EF is still tracking the object passed to the store.
        var message = await db.OutboxMessages.AsNoTracking().SingleAsync(CancellationToken.None);
        message.Id.ShouldBe(sample.Id);
        message.TenantId.ShouldBe(sample.TenantId);
        message.CorrelationId.ShouldBe(sample.CorrelationId);
        message.ProcessedOnUtc.ShouldBeNull();
        message.IsDead.ShouldBeFalse();
        message.Type.ShouldContain(nameof(SampleEvent));
    }
}
