using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Integration.Tests.Database;
using GhaylStack.Modules.Webhooks.Contracts.v1.DeleteWebhookSubscription;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Domain;
using GhaylStack.Modules.Webhooks.Features.v1.DeleteWebhookSubscription;
using GhaylStack.Modules.Webhooks.Localization;
using GhaylStack.PostgresSchema;
using Mediator;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Integration.Tests.Tests.Webhooks;

public sealed class WebhookRemovalRelationalTests(PostgresOperatorCluster cluster) : IClassFixture<PostgresOperatorCluster>
{
    private const string Owner = "owner";
    private const string Other = "other";
    private const string EventType = "example.created";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Timeout = 120_000)]
    public async Task NoTrackingDefaultRemovesAnAlreadyTrackedSubscriptionAndRetainsHistory()
    {
        await using var connection = await cluster.OpenDatabaseAsync(TestContext.Current.CancellationToken);
        var seed = await SeedAsync(connection);
        await using var db = Open(connection, Owner);
        Assert.Equal(QueryTrackingBehavior.NoTracking, db.ChangeTracker.QueryTrackingBehavior);
        var tracked = await db.Subscriptions.AsTracking().SingleAsync(row => row.Id == seed.Target, Token);
        Assert.True(tracked.IsActive);
        Assert.Equal(EntityState.Unchanged, db.Entry(tracked).State);
        var saves = new List<int>();
        db.SavedChanges += (_, args) => saves.Add(args.EntitiesSavedCount);

        var handler = new DeleteWebhookSubscriptionCommandHandler(db);
        var result = await handler.Handle(new DeleteWebhookSubscriptionCommand(seed.Target), Token);

        Assert.Equal(Unit.Value, result);
        Assert.Equal(1, Assert.Single(saves));
        await AssertStoredAsync(connection, seed, removed: true);
    }

    [Theory(Timeout = 120_000)]
    [InlineData(QueryTrackingBehavior.TrackAll)]
    [InlineData(QueryTrackingBehavior.NoTracking)]
    public async Task CancellationAtMaterializationLeavesBothTenantsIntactAndAllowsRetry(QueryTrackingBehavior tracking)
    {
        await using var connection = await cluster.OpenDatabaseAsync(TestContext.Current.CancellationToken);
        var seed = await SeedAsync(connection);
        var command = new DeleteWebhookSubscriptionCommand(seed.Target);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var probe = new CancelOnLoad(seed.Target, caller.Cancel);
        await using (var db = Open(connection, Owner, tracking, probe))
        {
            var saves = 0;
            db.SavedChanges += (_, _) => saves++;
            var handler = new DeleteWebhookSubscriptionCommandHandler(db);
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
                await handler.Handle(command, caller.Token).ConfigureAwait(true));

            Assert.Equal(1, probe.Calls);
            Assert.True(caller.IsCancellationRequested);
            Assert.Equal(caller.Token, error.CancellationToken);
            Assert.Equal(0, saves);
        }

        await AssertStoredAsync(connection, seed, removed: false);
        await using var retry = Open(connection, Owner, tracking);
        Assert.Equal(Unit.Value, await new DeleteWebhookSubscriptionCommandHandler(retry).Handle(command, Token));
        await AssertStoredAsync(connection, seed, removed: true);
    }

    [Fact(Timeout = 120_000)]
    public async Task ForeignAndAbsentSubscriptionsReturnNotFoundWithoutASave()
    {
        await using var connection = await cluster.OpenDatabaseAsync(TestContext.Current.CancellationToken);
        var seed = await SeedAsync(connection);
        await using var db = Open(connection, Owner);
        var attempts = 0;
        db.SavingChanges += (_, _) => attempts++;
        var handler = new DeleteWebhookSubscriptionCommandHandler(db);
        var foreign = Assert.Single(seed.OtherRows.Subscriptions).Id;

        foreach (var id in new[] { foreign, Guid.NewGuid() })
        {
            var error = await Assert.ThrowsAsync<NotFoundException>(async () =>
                await handler.Handle(new DeleteWebhookSubscriptionCommand(id), Token).ConfigureAwait(true));
            Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
            Assert.Equal("Webhooks.SubscriptionNotFound", error.MessageKey);
            Assert.Equal(typeof(WebhooksResources), error.ResourceSource);
            Assert.Equal(id, Assert.IsType<Guid>(Assert.Single(error.MessageArgs)));
            Assert.Empty(error.ErrorMessages);
            Assert.Equal($"Webhook subscription {id:D} was not found.", error.Message);
        }

        Assert.Equal(0, attempts);
        await AssertStoredAsync(connection, seed, removed: false);
    }

    private static WebhookDbContext Open(NpgsqlConnection connection, string tenantId,
        QueryTrackingBehavior tracking = QueryTrackingBehavior.NoTracking, params IInterceptor[] interceptors)
    {
        var accessor = new StaticMultiTenantContextAccessor<AppTenantInfo>(
            new AppTenantInfo(tenantId, tenantId) { IsActive = true });
        var assembly = typeof(PostgresScript).Assembly.GetName().Name!;
        var options = new DbContextOptionsBuilder<WebhookDbContext>()
            .UseNpgsql(connection, provider => provider.MigrationsAssembly(assembly))
            .UseQueryTrackingBehavior(tracking)
            .AddInterceptors(interceptors);
        return new WebhookDbContext(accessor, options.Options,
            Options.Create(new DatabaseOptions { MigrationsAssembly = assembly }), new TestHost());
    }

    private static async Task<Seed> SeedAsync(NpgsqlConnection connection)
    {
        await using var owner = Open(connection, Owner);
        await owner.Database.MigrateAsync(Token);
        var target = AddSubscriptionWithHistory(owner);
        var neighbor = Subscription();
        var inactive = Subscription();
        inactive.Deactivate();
        owner.Subscriptions.AddRange(neighbor, inactive);
        await owner.SaveChangesAsync(Token);

        await using var other = Open(connection, Other);
        var foreign = AddSubscriptionWithHistory(other);
        await other.SaveChangesAsync(Token);

        // Read the baseline back so timestamps have PostgreSQL precision.
        var ownerRows = await ReadAsync(connection, Owner);
        var otherRows = await ReadAsync(connection, Other);
        Assert.Equal(new[] { target, neighbor.Id, inactive.Id }.Order(), ownerRows.Subscriptions.Select(row => row.Id).Order());
        Assert.Equal(target, Assert.Single(ownerRows.Deliveries).SubscriptionId);
        Assert.Equal(foreign, Assert.Single(otherRows.Subscriptions).Id);
        Assert.Equal(foreign, Assert.Single(otherRows.Deliveries).SubscriptionId);
        return new Seed(target, ownerRows, otherRows);
    }

    private static WebhookSubscription Subscription() =>
        WebhookSubscription.Create("https://receiver.example.invalid/hook", [EventType], null);

    private static Guid AddSubscriptionWithHistory(WebhookDbContext db)
    {
        var subscription = Subscription();
        db.Subscriptions.Add(subscription);
        var delivery = WebhookDelivery.Create(subscription.Id, EventType, "{}", 2);
        delivery.RecordResult(202, true, null);
        db.Deliveries.Add(delivery);
        return subscription.Id;
    }

    private static async Task<Rows> ReadAsync(NpgsqlConnection connection, string tenantId)
    {
        await using var db = Open(connection, tenantId);
        return new Rows(await db.Subscriptions.ToArrayAsync(Token), await db.Deliveries.ToArrayAsync(Token));
    }

    private static async Task AssertStoredAsync(NpgsqlConnection connection, Seed seed, bool removed)
    {
        var expected = seed.OwnerRows;
        if (removed)
        {
            expected = expected with { Subscriptions = expected.Subscriptions.Where(row => row.Id != seed.Target).ToArray() };
        }

        Assert.Equivalent(expected, await ReadAsync(connection, Owner), strict: true);
        Assert.Equivalent(seed.OtherRows, await ReadAsync(connection, Other), strict: true);
    }

    private sealed record Rows(WebhookSubscription[] Subscriptions, WebhookDelivery[] Deliveries);
    private sealed record Seed(Guid Target, Rows OwnerRows, Rows OtherRows);

    private sealed class CancelOnLoad(Guid target, Action cancel) : IMaterializationInterceptor
    {
        internal int Calls { get; private set; }

        public object InitializedInstance(MaterializationInterceptionData materializationData, object entity)
        {
            if (entity is WebhookSubscription row && row.Id == target)
            {
                Calls++;
                cancel();
            }

            return entity;
        }
    }

    private sealed class TestHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "IntegrationTests";
        public string ApplicationName { get; set; } = nameof(WebhookRemovalRelationalTests);
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
