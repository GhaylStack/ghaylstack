using System.Diagnostics.Metrics;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Inbox;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Eventing.Persistence;
using GhaylStack.Framework.Eventing.Serialization;
using GhaylStack.Framework.Eventing.Telemetry;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Framework.Tests.Eventing;

internal sealed record DeliveryEnvelope(Guid Id, DateTime OccurredOnUtc, string? TenantId, string Detail) : IIntegrationEvent
{
    public string CorrelationId => "correlation";
    public string Source => "fixture";
    internal static DeliveryEnvelope Create() =>
        new(Guid.NewGuid(), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), "tenant-a", "sample");
}

public sealed class DurableEventTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(15);

    [Fact]
    public void UsesRuntimeFieldsAndAcceptsOlderContractVersionsWithoutActivatingOtherTypes()
    {
        var serializer = new JsonEventSerializer();
        var value = DeliveryEnvelope.Create();
        var type = value.GetType();
        string previous = type.AssemblyQualifiedName!.Replace(
            $"Version={type.Assembly.GetName().Version}", "Version=0.1.0.0", StringComparison.Ordinal);
        string payload = serializer.Serialize(value);
        Assert.Contains("\"detail\":\"sample\"", payload, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', payload);
        Assert.Equal(value, serializer.Deserialize(payload, previous));
        Assert.Equal(value, serializer.Deserialize(payload, type.FullName!));
        Assert.Null(serializer.Deserialize("{}", typeof(FileInfo).AssemblyQualifiedName!));
        Assert.Null(serializer.Deserialize("{}", "Missing.Type, NoAssembly"));
        Assert.Throws<JsonException>(() => serializer.Deserialize("{", previous));
    }

    [Fact]
    public async Task BusinessRollbackReleasesEnlistmentAndLaterWritesCanCommit()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(Ct);
        var registry = new AmbientDbTransactionRegistry();
        var businessOptions = new DbContextOptionsBuilder().UseSqlite(connection).AddInterceptors(registry).Options;
        using var business = new DbContext(businessOptions);
        using var database = Context(connection);
        await database.Database.EnsureCreatedAsync(Ct);
        var store = Store(database, TimeProvider.System, registry);

        using (var transaction = await business.Database.BeginTransactionAsync(Ct))
        {
            await store.AddAsync(DeliveryEnvelope.Create(), Ct);
            await store.AddAsync(DeliveryEnvelope.Create(), Ct);
            Assert.Equal(2, await database.OutboxMessages.CountAsync(Ct));
            await transaction.RollbackAsync(Ct);
        }

        Assert.False(await database.OutboxMessages.AnyAsync(Ct));
        Assert.Null(database.Database.CurrentTransaction);
        var independent = DeliveryEnvelope.Create();
        await store.AddAsync(independent, Ct);
        using (var transaction = await business.Database.BeginTransactionAsync(Ct))
        {
            await store.AddAsync(DeliveryEnvelope.Create(), Ct);
            await transaction.CommitAsync(Ct);
        }

        Assert.Equal(2, await database.OutboxMessages.CountAsync(Ct));
        var row = await database.OutboxMessages.SingleAsync(item => item.Id == independent.Id, Ct);
        Assert.Equal(independent.GetType().AssemblyQualifiedName, row.Type);
        Assert.Equal(independent.TenantId, row.TenantId);
        Assert.Equal(independent.CorrelationId, row.CorrelationId);
        Assert.Equal(independent.OccurredOnUtc, row.CreatedOnUtc);
        Assert.Equal(independent, new JsonEventSerializer().Deserialize(row.Payload, row.Type));
    }

    [Fact]
    public async Task ExpiredLeaseCanBeReclaimedAndStaleWorkerCannotFinishIt()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(Ct);
        using var database = Context(connection);
        await database.Database.EnsureCreatedAsync(Ct);
        var time = new ManualClock();
        var store = Store(database, time, new AmbientDbTransactionRegistry());
        await store.AddAsync(DeliveryEnvelope.Create(), Ct);
        var stalled = Assert.Single(await store.ClaimBatchAsync(1, "first", Lease, Ct));
        time.Advance(Lease);
        Assert.Empty(await store.ClaimBatchAsync(1, "second", Lease, Ct));
        time.Advance(TimeSpan.FromSeconds(1));
        var current = Assert.Single(await store.ClaimBatchAsync(1, "second", Lease, Ct));
        Assert.Equal(stalled.Id, current.Id);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => store.MarkAsProcessedAsync(stalled, Ct));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => store.MarkAsFailedAsync(stalled, "stale", true, Ct));
        await store.MarkAsProcessedAsync(current, Ct);
        var saved = await database.OutboxMessages.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(time.GetUtcNow().UtcDateTime, saved.ProcessedOnUtc);
        Assert.Null(saved.ClaimedBy);
        Assert.Null(saved.ClaimedUntilUtc);
        Assert.False(saved.IsDead);
    }

    [Fact]
    public async Task RetriesBecomeDueAtTheBoundaryAndSaturateAtConfiguredCap()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(Ct);
        using var database = Context(connection);
        await database.Database.EnsureCreatedAsync(Ct);
        var time = new ManualClock();
        var settings = new EventingOptions { OutboxRetryBaseDelaySeconds = 0, OutboxRetryMaxDelaySeconds = 80 };
        var store = Store(database, time, new AmbientDbTransactionRegistry(), settings);
        await store.AddAsync(DeliveryEnvelope.Create(), Ct);
        foreach (int delay in new[] { 30, 60, 80, 80 })
        {
            var row = Assert.Single(await store.ClaimBatchAsync(1, "worker", Lease, Ct));
            await store.MarkAsFailedAsync(row, "sensitive diagnostic", false, Ct);
            Assert.Equal(time.GetUtcNow().UtcDateTime.AddSeconds(delay), row.NextRetryAt);
            Assert.DoesNotContain("sensitive", row.LastError!, StringComparison.Ordinal);
            time.Advance(TimeSpan.FromSeconds(delay - 1));
            Assert.Empty(await store.ClaimBatchAsync(1, "worker", Lease, Ct));
            time.Advance(TimeSpan.FromSeconds(1));
        }

        var last = Assert.Single(await store.ClaimBatchAsync(1, "worker", Lease, Ct));
        Assert.Equal(4, last.RetryCount);
        Assert.Equal(TimeSpan.FromSeconds(80), settings.RetryDelay(int.MaxValue));
    }

    [Fact]
    public async Task DeadLetterCountersMatchActualTransitionsAndRedrivePreservesEnvelope()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(Ct);
        using var database = Context(connection);
        await database.Database.EnsureCreatedAsync(Ct);
        var store = Store(database, new ManualClock(), new AmbientDbTransactionRegistry());
        var oldest = DeliveryEnvelope.Create();
        await store.AddAsync(oldest with { Id = Guid.NewGuid(), OccurredOnUtc = oldest.OccurredOnUtc.AddDays(1) }, Ct);
        await store.AddAsync(oldest, Ct);
        await store.AddAsync(oldest with { Id = Guid.NewGuid(), OccurredOnUtc = oldest.OccurredOnUtc.AddDays(2) }, Ct);
        var batch = await store.ClaimBatchAsync(2, "worker", Lease, Ct);
        Assert.Equal(oldest.Id, batch[0].Id);

        var local = new AsyncLocal<bool> { Value = true };
        using var listener = new MeterListener();
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        listener.InstrumentPublished = (instrument, target) =>
        {
            if (instrument.Meter.Name == EventingTelemetry.MeterName)
            {
                target.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((instrument, count, _, _) =>
        {
            if (local.Value)
            {
                counts[instrument.Name] = counts.GetValueOrDefault(instrument.Name) + count;
            }
        });
        listener.Start();

        foreach (var row in batch)
        {
            await store.MarkAsFailedAsync(row, "failed", true, Ct);
            Assert.Null(row.NextRetryAt);
        }

        Assert.Equal(oldest.Id, Assert.Single(await store.GetDeadLetteredAsync(1, Ct)).Id);
        Assert.Equal(1, await store.RedriveDeadLettersAsync([oldest.Id, Guid.NewGuid()], Ct));
        Assert.Equal(0, await store.RedriveDeadLettersAsync([oldest.Id], Ct));
        Assert.Single(await store.GetDeadLetteredAsync(0, Ct));
        var redriven = Assert.Single(await store.ClaimBatchAsync(1, "replay", Lease, Ct));
        Assert.Equal(oldest.Id, redriven.Id);
        Assert.Equal(batch[0].Payload, redriven.Payload);
        Assert.Equal(0, redriven.RetryCount);
        Assert.Null(redriven.LastError);
        Assert.Equal(1, await store.RedriveDeadLettersAsync([], Ct));
        Assert.Empty(await store.GetDeadLetteredAsync(0, Ct));
        Assert.Equal(2, counts["ghayl.eventing.outbox.deadlettered"]);
        Assert.Equal(2, counts["ghayl.eventing.outbox.redriven"]);
    }

    [Fact]
    public async Task DuplicateInboxMarkDoesNotFlushPendingWritesOrConcealOtherFailures()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(Ct);
        using var database = Context(connection);
        await database.Database.EnsureCreatedAsync(Ct);
        var store = new EfCoreInboxStore(database, TimeProvider.System);
        var key = Guid.NewGuid();
        var pending = database.OutboxMessages.Add(new OutboxMessage { Id = Guid.NewGuid() });
        await store.MarkProcessedAsync(key, "alpha", null, "sample", Ct);
        await store.MarkProcessedAsync(key, "alpha", null, "sample", Ct);
        Assert.Equal(EntityState.Added, pending.State);
        Assert.False(await database.OutboxMessages.AnyAsync(Ct));
        Assert.True(await store.HasProcessedAsync(key, "alpha", Ct));
        Assert.False(await store.HasProcessedAsync(key, "beta", Ct));
        Assert.Single(await database.InboxMessages.AsNoTracking().ToListAsync(Ct));
        await database.Database.ExecuteSqlAsync($"CREATE TRIGGER reject_marker BEFORE INSERT ON InboxMessages BEGIN SELECT RAISE(ABORT, 'blocked'); END", Ct);
        await Assert.ThrowsAsync<SqliteException>(() => store.MarkProcessedAsync(key, "beta", null, "sample", Ct));
        Assert.Equal(EntityState.Added, pending.State);
    }

    [Fact]
    public async Task ConcurrentInboxMarkersConvergeOnOneRow()
    {
        string source = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared";
        using var anchor = new SqliteConnection(source);
        await anchor.OpenAsync(Ct);
        using var database = Context(anchor);
        await database.Database.EnsureCreatedAsync(Ct);
        var key = Guid.NewGuid();
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = RecordAsync();
        var second = RecordAsync();
        start.SetResult();
        await Task.WhenAll(first, second);
        Assert.Single(await database.InboxMessages.AsNoTracking().ToListAsync(Ct));

        async Task RecordAsync()
        {
            using var connection = new SqliteConnection(source);
            await connection.OpenAsync(Ct).ConfigureAwait(true);
            using var separate = Context(connection);
            var inbox = new EfCoreInboxStore(separate, TimeProvider.System);
            await start.Task.WaitAsync(Ct).ConfigureAwait(true);
            await inbox.MarkProcessedAsync(key, "consumer", null, "sample", Ct).ConfigureAwait(true);
        }
    }

    private static EventingDbContext Context(SqliteConnection connection)
    {
        var options = new DbContextOptionsBuilder<EventingDbContext>().UseSqlite(connection).Options;
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(Environments.Development);
        return new EventingDbContext(Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>(), options,
            Options.Create(new DatabaseOptions { Provider = "Sqlite", ConnectionString = connection.ConnectionString }), environment);
    }

    private static EfCoreOutboxStore Store(
        EventingDbContext database, TimeProvider time, AmbientDbTransactionRegistry registry, EventingOptions? settings = null) =>
        new(database, new JsonEventSerializer(), NullLogger<EfCoreOutboxStore>.Instance, time,
            Options.Create(settings ?? new EventingOptions()), registry);

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        internal void Advance(TimeSpan delta) => _now += delta;
    }
}
