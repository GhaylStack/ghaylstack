using System.Data.Common;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using GhaylStack.Modules.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.Events;
using GhaylStack.Modules.Multitenancy.Contracts.v1.RenewTenant;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Multitenancy.Features.v1.RenewTenant;
using GhaylStack.Modules.Multitenancy.Services;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.Extensions;
using Xunit;

namespace Multitenancy.Tests;

public sealed class TenantRenewalTransactionTests
{
    private static readonly DateTime Expiry = new(2096, 1, 31, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task RejectedAppendRollsBackBothWritesAndTwoSuccessfulRenewalsStack()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = NewDatabase();
        await SeedAsync(db, ct);
        using var services = new ServiceCollection().BuildServiceProvider();
        var writer = new RecordingWriter(db) { FailAfterInsert = true };
        var handler = Handler(db, services, writer);
        var command = new RenewTenantCommand("alpha", "plus");
        await Assert.ThrowsAsync<InvalidOperationException>(() => handler.Handle(command, ct).AsTask());

        var original = await TenantAsync(db, "alpha", ct);
        Assert.Equal(Expiry, original.ValidUpto);
        Assert.Equal("Base", original.Plan);
        Assert.Equal(0, await EventCountAsync(db, ct));

        writer.FailAfterInsert = false;
        var first = await handler.Handle(command, ct);
        var second = await handler.Handle(new RenewTenantCommand("alpha", null), ct);
        Assert.Equal(Expiry.AddMonths(1), first.ValidUpto);
        Assert.Equal(first.ValidUpto.AddMonths(1), second.ValidUpto);
        Assert.True(first.PlanChanged);
        Assert.False(second.PlanChanged);
        Assert.Equal("Plus", second.PlanKey);
        Assert.Equal(second.ValidUpto, (await TenantAsync(db, "alpha", ct)).ValidUpto);
        Assert.Equal(Expiry, (await TenantAsync(db, "beta", ct)).ValidUpto);
        Assert.Equal(2, await EventCountAsync(db, ct));
        var events = writer.Accepted;
        Assert.Equal(2, events.Count);
        Assert.Equal(Expiry, events[0].PeriodStartUtc);
        Assert.Equal(first.ValidUpto, events[0].PeriodEndUtc);
        Assert.Equal(first.ValidUpto, events[1].PeriodStartUtc);
        Assert.Equal(second.ValidUpto, events[1].PeriodEndUtc);
        Assert.Equal("alpha", events[1].TenantId);
        Assert.Equal("Plus", events[1].PlanKey);
        Assert.Equal(Expiry.AddDays(-1), events[1].OccurredOnUtc);
        Assert.NotEqual(events[0].Id, events[1].Id);
        Assert.NotEqual(events[0].CorrelationId, events[1].CorrelationId);
    }

    [Fact]
    public async Task UnverifiedTransactionRefusesRenewalBeforeAnyAppend()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = NewDatabase();
        await SeedAsync(db, ct);
        using var services = new ServiceCollection().BuildServiceProvider();
        var writer = new RecordingWriter(db) { RefuseEnlistment = true };
        var handler = Handler(db, services, writer);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.Handle(new RenewTenantCommand("alpha", "plus"), ct).AsTask());

        Assert.Equal(Expiry, (await TenantAsync(db, "alpha", ct)).ValidUpto);
        Assert.Empty(writer.Accepted);
        Assert.Equal(0, await EventCountAsync(db, ct));
    }

    private static RenewTenantCommandHandler Handler(TenantDbContext db, IServiceProvider services,
        IOutboxWriter writer)
    {
        var options = Options.Create(new TenantBillingOptions());
        var clock = new Clock();
        var catalog = new TenantService(null!, Options.Create(new DatabaseOptions()), services, db, null!,
            clock, options, NullLogger<TenantService>.Instance);
        var mediator = Substitute.For<IMediator>();
        var term = new PlanTermResponse(Guid.NewGuid(), "Plus", "Plus", default, 1, 0m, "USD");
        mediator.ReturnsForAll<ValueTask<PlanTermResponse>>(_ => new(term));
        return new RenewTenantCommandHandler(catalog, mediator, writer, options, clock);
    }

    private static TenantDbContext NewDatabase()
        => new(new DbContextOptionsBuilder<TenantDbContext>().UseSqlite("Data Source=:memory:").Options);

    private static async Task SeedAsync(TenantDbContext db, CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        await db.Database.EnsureCreatedAsync(ct).ConfigureAwait(false);
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE AppendProbe (EventId TEXT PRIMARY KEY)", ct)
            .ConfigureAwait(false);
        foreach (var id in new[] { "alpha", "beta" })
        {
            db.Set<AppTenantInfo>().Add(new AppTenantInfo(id, id, string.Empty, "operator@example.invalid", null)
            {
                IsActive = true,
                Plan = "Base",
                ValidUpto = Expiry
            });
        }

        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private static Task<AppTenantInfo> TenantAsync(TenantDbContext db, string id, CancellationToken ct)
        => db.Set<AppTenantInfo>().AsNoTracking().SingleAsync(t => t.Id == id, ct);

    private static Task<int> EventCountAsync(TenantDbContext db, CancellationToken ct)
        => db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM AppendProbe").SingleAsync(ct);

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Expiry.AddDays(-1));
    }

    private sealed class RecordingWriter(TenantDbContext db) : ITransactionalOutboxWriter
    {
        internal List<TenantRenewedIntegrationEvent> Accepted { get; } = [];
        internal bool FailAfterInsert { get; set; }
        internal bool RefuseEnlistment { get; init; }

        public bool IsEnlistedIn(DbTransaction transaction) => !RefuseEnlistment &&
            ReferenceEquals(transaction, db.Database.CurrentTransaction?.GetDbTransaction());

        public async Task AddAsync(IIntegrationEvent @event, CancellationToken ct = default)
        {
            var renewal = Assert.IsType<TenantRenewedIntegrationEvent>(@event);
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO AppendProbe (EventId) VALUES ({renewal.Id})", ct).ConfigureAwait(false);
            if (FailAfterInsert)
            {
                throw new InvalidOperationException("Append declined after insert.");
            }

            Accepted.Add(renewal);
        }
    }
}
