using System.Diagnostics;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Eventing.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.Events;
using GhaylStack.Modules.Multitenancy.Data;
using Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Integration.Tests.Tests.Multitenancy;

[Collection(GhaylCollectionDefinition.Name)]
public sealed class RenewalCommitTests(GhaylWebApplicationFactory host)
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    [Fact]
    public async Task RefusedEventMustRollBackValidityAndPermitOneSuccessfulRetry()
    {
        using var client = await new AuthHelper(host).CreateRootAdminClientAsync(_ct);
        var target = await EnrollAsync(client);
        var initial = await InspectAsync(target);
        Assert.Empty(initial.Renewals);

        var fault = new StopFirstAppend(target.Id);
        using (var scope = host.Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<TenantDbContext>();
            var logger = context.GetService<IDiagnosticsLogger<DbLoggerCategory.Update>>();
            var source = Assert.IsType<DiagnosticListener>(logger.DiagnosticSource);
            using var subscription = source.Subscribe(fault, static name => name == CoreEventId.SaveChangesStarting.Name);
            using var refused = await SubmitAsync(client, target);
            Assert.InRange((int)refused.StatusCode, 500, 599);
            Assert.Equal(1, fault.Fired);
        }

        var afterFailure = await InspectAsync(target);
        Assert.Equal(initial.End, afterFailure.End);
        Assert.Empty(afterFailure.Renewals);
        Assert.Equal(initial.End, await StatusAsync(client, target));
        Assert.True(fault.Enlisted);

        var next = await ExtendAsync(client, target);
        var final = await InspectAsync(target);
        Assert.Equal(initial.End.AddMonths(1), final.End);
        Assert.Equal(final.End, next);
        Assert.Equal(final.End, await StatusAsync(client, target));
        VerifyWindow(Assert.Single(final.Renewals), target, initial.End, final.End);
    }

    [Fact]
    public async Task TwoIntentionalRenewalsContendingOnOneCatalogRowMustStack()
    {
        using var client = await new AuthHelper(host).CreateRootAdminClientAsync(_ct);
        var target = await EnrollAsync(client);
        var initial = await InspectAsync(target);
        Assert.Empty(initial.Renewals);

        var options = host.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value;
        await using var supervisor = new NpgsqlConnection(options.ConnectionString);
        await supervisor.OpenAsync(_ct);
        await using var hold = await supervisor.BeginTransactionAsync(_ct);

        // Use the catalog mapping from this build instead of relying on a default search path.
        using (var scope = host.Services.CreateScope())
        {
            var table = scope.ServiceProvider.GetRequiredService<TenantDbContext>().Model
                .FindEntityType(typeof(AppTenantInfo))!;
            var sql = scope.ServiceProvider.GetRequiredService<TenantDbContext>()
                .GetService<Microsoft.EntityFrameworkCore.Storage.ISqlGenerationHelper>();
            var name = sql.DelimitIdentifier(table.GetTableName()!, table.GetSchema());
            await using var lockRow = new NpgsqlCommand(
                $"SELECT \"Id\" FROM {name} WHERE \"Id\" = $1 FOR UPDATE", supervisor, hold);
            lockRow.Parameters.AddWithValue(target.Id);
            Assert.Equal(target.Id, await lockRow.ExecuteScalarAsync(_ct));
        }

        var first = ExtendAsync(client, target);
        var second = ExtendAsync(client, target);
        bool overlap;
        try
        {
            overlap = await ContendingAsync(supervisor, hold);
        }
        finally
        {
            await hold.RollbackAsync(CancellationToken.None);
        }

        var ends = await Task.WhenAll(first, second);
        Assert.True(overlap, "Two independent database sessions must have reached the catalog barrier.");
        var middle = initial.End.AddMonths(1);
        var end = middle.AddMonths(1);
        Assert.Equal(new[] { middle, end }, ends.Order());
        var final = await InspectAsync(target);
        Assert.Equal(end, final.End);
        Assert.Equal(end, await StatusAsync(client, target));
        Assert.Equal(2, final.Renewals.Length);
        VerifyWindow(final.Renewals[0], target, initial.End, middle);
        VerifyWindow(final.Renewals[1], target, middle, end);
        Assert.NotEqual(final.Renewals[0].Id, final.Renewals[1].Id);
    }

    private async Task<bool> ContendingAsync(NpgsqlConnection source, NpgsqlTransaction hold)
    {
        const string blocked = """
            WITH RECURSIVE waits(pid) AS (
                SELECT pg_backend_pid()
                UNION
                SELECT activity.pid FROM pg_stat_activity AS activity
                JOIN waits ON waits.pid = ANY(pg_blocking_pids(activity.pid))
                WHERE activity.datname = current_database()
            )
            SELECT count(*) >= 3 FROM waits
            """;
        await using var inspect = new NpgsqlCommand(blocked, source, hold);
        await using var refresh = new NpgsqlCommand("SELECT pg_stat_clear_snapshot()", source, hold);
        var elapsed = Stopwatch.StartNew();
        do
        {
            await refresh.ExecuteNonQueryAsync(_ct);
            if (await inspect.ExecuteScalarAsync(_ct) is true) return true;
            await Task.Delay(40, _ct);
        }
        while (elapsed.Elapsed < TimeSpan.FromSeconds(10));
        return false;
    }

    private async Task<Target> EnrollAsync(HttpClient client)
    {
        var nonce = Guid.NewGuid().ToString("N")[..10];
        var target = new Target("term-" + nonce, "plan-" + nonce);
        using var plan = await client.PostAsJsonAsync("/api/v1/billing/plans",
            new { key = target.Plan, name = target.Plan, currency = "USD", monthlyBasePrice = 13m }, _ct);
        Assert.Equal(HttpStatusCode.OK, plan.StatusCode);
        using var tenant = await client.PostAsJsonAsync(TestConstants.TenantsBasePath, new
        {
            id = target.Id,
            name = "Terms " + nonce,
            adminEmail = $"terms-{nonce}@example.com",
            adminPassword = TestConstants.DefaultPassword,
            issuer = target.Id + ".issuer",
            planKey = target.Plan
        }, _ct);
        Assert.Equal(HttpStatusCode.Created, tenant.StatusCode);
        return target;
    }

    private Task<HttpResponseMessage> SubmitAsync(HttpClient client, Target target) =>
        client.PostAsJsonAsync($"{TestConstants.TenantsBasePath}/{target.Id}/renew",
            new { tenantId = target.Id, planKey = target.Plan }, _ct);

    private async Task<DateTime> ExtendAsync(HttpClient client, Target target)
    {
        using var result = await SubmitAsync(client, target);
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        return Assert.IsType<Stamp>(await result.Content.ReadFromJsonAsync<Stamp>(_ct)).ValidUpto;
    }

    private async Task<DateTime> StatusAsync(HttpClient client, Target target)
    {
        using var response = await client.GetAsync($"{TestConstants.TenantsBasePath}/{target.Id}/status", _ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.IsType<Stamp>(await response.Content.ReadFromJsonAsync<Stamp>(_ct)).ValidUpto;
    }

    private async Task<Snapshot> InspectAsync(Target target)
    {
        using var scope = host.Services.CreateScope();
        var services = scope.ServiceProvider;
        var catalog = services.GetRequiredService<TenantDbContext>().Set<AppTenantInfo>().AsNoTracking();
        var root = await catalog.SingleAsync(x => x.Id == TestConstants.RootTenantId, _ct);
        services.GetRequiredService<IMultiTenantContextSetter>().MultiTenantContext =
            new MultiTenantContext<AppTenantInfo>(root);
        var end = await catalog.Where(x => x.Id == target.Id).Select(x => x.ValidUpto).SingleAsync(_ct);
        var rows = await services.GetRequiredService<EventingDbContext>().OutboxMessages.AsNoTracking()
            .Where(x => x.TenantId == target.Id).ToListAsync(_ct);
        var codec = services.GetRequiredService<IEventSerializer>();
        var events = rows.Where(IsRenewal)
            .Select(x => Assert.IsType<TenantRenewedIntegrationEvent>(codec.Deserialize(x.Payload, x.Type)))
            .OrderBy(x => x.PeriodStartUtc).ToArray();
        return new Snapshot(end, events);
    }

    private static bool IsRenewal(OutboxMessage row) =>
        row.Type.StartsWith(typeof(TenantRenewedIntegrationEvent).FullName + ",", StringComparison.Ordinal);

    private static void VerifyWindow(TenantRenewedIntegrationEvent entry, Target target, DateTime from, DateTime to)
    {
        Assert.Equal(target.Id, entry.TenantId);
        Assert.Equal(target.Plan, entry.PlanKey);
        Assert.False(entry.PlanChanged);
        Assert.NotEqual(Guid.Empty, entry.Id);
        Assert.NotEqual(Guid.Empty, entry.PlanId);
        Assert.Equal(from, entry.PeriodStartUtc);
        Assert.Equal(to, entry.PeriodEndUtc);
    }

    private sealed record Target(string Id, string Plan);
    private sealed record Stamp(DateTime ValidUpto);
    private sealed record Snapshot(DateTime End, TenantRenewedIntegrationEvent[] Renewals);

    // Observe the actual scoped event store. No replacement for the writer or the database.
    private sealed class StopFirstAppend(string owner) : IObserver<KeyValuePair<string, object?>>
    {
        private int _fired;
        internal int Fired => Volatile.Read(ref _fired);
        internal bool Enlisted { get; private set; }

        public void OnNext(KeyValuePair<string, object?> value)
        {
            if (value.Key != CoreEventId.SaveChangesStarting.Name ||
                value.Value is not DbContextEventData { Context: EventingDbContext store }) return;
            var target = store.ChangeTracker.Entries<OutboxMessage>()
                .Any(x => x.State == EntityState.Added && x.Entity.TenantId == owner && IsRenewal(x.Entity));
            if (!target || Interlocked.Increment(ref _fired) != 1) return;

            Enlisted = store.Database.CurrentTransaction is not null;
            throw new InvalidOperationException("Isolated renewal append refused.");
        }

        public void OnCompleted() { /* The scope owns the listener. */ }
        public void OnError(Exception error) { /* Fired must still be observable by the test. */ }
    }
}
