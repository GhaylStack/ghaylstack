using System.Globalization;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Quota;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace Integration.Tests.Tests.Quota;

public sealed class ValkeyQuotaTests
{
    private const QuotaResource Monthly = QuotaResource.ApiCalls;
    private const QuotaResource Storage = QuotaResource.StorageBytes;

    [Fact]
    public async Task IndependentConnectionsEnforceOneCeilingAndRetainEachTenantMonth()
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        budget.CancelAfter(TimeSpan.FromMinutes(3));
        var ct = budget.Token;
        await using var server = new RedisBuilder("valkey/valkey:9.2.1-alpine").Build();
        await server.StartAsync(ct);
        await using var first = await ConnectionMultiplexer.ConnectAsync(server.GetConnectionString()).WaitAsync(ct);
        await using var second = await ConnectionMultiplexer.ConnectAsync(server.GetConnectionString()).WaitAsync(ct);

        // Pin the accounting month to keep the acceptance result independent of the host date.
        var clock = new LedgerClock(new DateTimeOffset(2040, 2, 15, 23, 0, 0, TimeSpan.Zero));
        var a = Service(first, clock);
        var b = Service(second, clock);
        var db = second.GetDatabase();
        const string key = "review:quota:one:ApiCalls:204002";
        var reset = new DateTimeOffset(2040, 3, 1, 0, 0, 0, TimeSpan.Zero);
        long expiry = reset.AddDays(90).ToUnixTimeSeconds();

        var charges = await Task.WhenAll(Enumerable.Range(0, 160)
            .Select(i => (i % 2 == 0 ? a : b).CheckAndRecordAsync("one", Monthly, 1, ct).AsTask()));
        charges.Count(result => result.Allowed).ShouldBe(17);
        charges.Where(result => result.Allowed).Select(result => result.CurrentUsage).Order()
            .ShouldBe(Enumerable.Range(1, 17).Select(i => (long)i));
        charges.Where(result => !result.Allowed).ShouldAllBe(result => result.CurrentUsage == 17);
        charges.ShouldAllBe(result => result.ResetAtUtc == reset && result.Limit == 17);
        (await db.StringGetAsync(key).WaitAsync(ct)).ToString().ShouldBe("17");
        (await Expiration(db, key, ct)).ShouldBe(expiry);

        // An over-limit attempt cannot refresh the key even if the retention policy changes.
        var longer = Service(first, clock, 120);
        (await longer.CheckAndRecordAsync("one", Monthly, long.MaxValue, ct)).Allowed.ShouldBeFalse();
        (await Expiration(db, key, ct)).ShouldBe(expiry);
        (await b.GetCurrentAsync("one", Monthly, ct)).ShouldBe(17);
        (await a.GetCurrentAsync("two", Monthly, ct)).ShouldBe(0);
        (await b.RecordAsync("two", Monthly, 29, ct)).ShouldBe(29);
        (await Expiration(db, "review:quota:two:ApiCalls:204002", ct)).ShouldBe(expiry);

        clock.Now = reset;
        (await a.GetCurrentAsync("one", Monthly, ct)).ShouldBe(0);
        (await b.CheckAndRecordAsync("one", Monthly, 2, ct)).CurrentUsage.ShouldBe(2);
        (await a.GetForPeriodAsync("one", Monthly, 2040, 2, ct)).ShouldBe(17);
        (await b.GetForPeriodAsync("two", Monthly, 2040, 2, ct)).ShouldBe(29);
        (await Expiration(db, "review:quota:one:ApiCalls:204003", ct))
            .ShouldBe(reset.AddMonths(1).AddDays(90).ToUnixTimeSeconds());
        (await db.KeyExistsAsync("quota:one:ApiCalls:204002").WaitAsync(ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task ExactSignedCorrectionsPreserveStorageExpiryAndNeverMutateInvalidBalances()
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        budget.CancelAfter(TimeSpan.FromMinutes(3));
        var ct = budget.Token;
        await using var server = new RedisBuilder("valkey/valkey:9.2.1-alpine").Build();
        await server.StartAsync(ct);
        await using var connection = await ConnectionMultiplexer.ConnectAsync(server.GetConnectionString()).WaitAsync(ct);
        var db = connection.GetDatabase();
        var ledger = Service(connection, TimeProvider.System);
        const string key = "review:quota:capacity:StorageBytes";

        async Task PreviewAsync() => await ledger.CheckAsync("capacity", Storage, 1, ct);
        async Task ChargeAsync() => await ledger.CheckAndRecordAsync("capacity", Storage, 1, ct);
        async Task AdjustAsync(long units) => await ledger.RecordAsync("capacity", Storage, units, ct);

        (await ledger.RecordAsync("capacity", Storage, 9_007_199_254_740_993L, ct)).ShouldBe(9_007_199_254_740_993L);
        (await Expiration(db, key, ct)).ShouldBe(-1);
        (await db.KeyExpireAsync(key, TimeSpan.FromHours(2)).WaitAsync(ct)).ShouldBeTrue();
        var expiry = await Expiration(db, key, ct);
        expiry.ShouldBeGreaterThan(0L);
        (await ledger.RecordAsync("capacity", Storage, -9_007_199_254_740_994L, ct)).ShouldBe(-1);
        (await ledger.RecordAsync("capacity", Storage, 1, ct)).ShouldBe(0);
        (await ledger.RecordAsync("capacity", Storage, long.MinValue, ct)).ShouldBe(long.MinValue);
        await Should.ThrowAsync<OverflowException>(() => AdjustAsync(-1));
        (await ledger.GetCurrentAsync("capacity", Storage, ct)).ShouldBe(long.MinValue);
        (await ledger.RecordAsync("capacity", Storage, long.MaxValue, ct)).ShouldBe(-1);
        (await ledger.RecordAsync("capacity", Storage, 1, ct)).ShouldBe(0);
        (await ledger.RecordAsync("capacity", Storage, long.MaxValue, ct)).ShouldBe(long.MaxValue);
        await Should.ThrowAsync<OverflowException>(() => AdjustAsync(1));
        (await ledger.GetCurrentAsync("capacity", Storage, ct)).ShouldBe(long.MaxValue);
        (await Expiration(db, key, ct)).ShouldBe(expiry);

        // Independent integer oracle for unlike signs, cancellation, carries and borrows.
        long[] values = [long.MinValue, -9_007_199_254_740_993L, -10_000_000_000L, -999, -1, 0,
            1, 999, 10_000_000_000L, 9_007_199_254_740_993L, long.MaxValue];
        foreach (var (prior, change) in values.SelectMany(left => values.Select(right => (left, right))))
        {
            var expected = (Int128)prior + change;
            await db.StringSetAsync(key, prior).WaitAsync(ct);
            if (expected < long.MinValue || expected > long.MaxValue)
            {
                await Should.ThrowAsync<OverflowException>(() => AdjustAsync(change));
                expected = prior;
            }
            else
            {
                (await ledger.RecordAsync("capacity", Storage, change, ct)).ShouldBe((long)expected);
            }

            (await db.StringGetAsync(key).WaitAsync(ct)).ToString().ShouldBe(expected.ToString(CultureInfo.InvariantCulture));
        }

        foreach (string corrupt in new[] { "", "-0", "01", "+4", "1.0", "9223372036854775808", "-9223372036854775809", "nan" })
        {
            await db.StringSetAsync(key, corrupt, TimeSpan.FromHours(2)).WaitAsync(ct);
            var before = await Expiration(db, key, ct);
            await Should.ThrowAsync<InvalidDataException>(PreviewAsync);
            await Should.ThrowAsync<InvalidDataException>(ChargeAsync);
            await Should.ThrowAsync<InvalidDataException>(() => AdjustAsync(1));
            (await db.StringGetAsync(key).WaitAsync(ct)).ToString().ShouldBe(corrupt);
            (await Expiration(db, key, ct)).ShouldBe(before);
        }
    }

    private static async Task<long> Expiration(IDatabase db, string key, CancellationToken ct)
        => (long)await db.ExecuteAsync("EXPIRETIME", key).WaitAsync(ct);

    private static RedisQuotaService Service(IConnectionMultiplexer redis, TimeProvider clock, int days = 90)
    {
        var settings = new QuotaOptions { KeyPrefix = "review:", PeriodCounterRetentionDays = days };
        settings.Plans[settings.DefaultPlan] = new() { [Monthly] = 17 };
        return new(redis, settings, new QuotaPlanResolver(settings), [], clock, NullLogger<RedisQuotaService>.Instance);
    }

    private sealed class LedgerClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
