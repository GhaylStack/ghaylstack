using System.Linq.Expressions;
using System.Net;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Webhooks.Contracts.v1.DeleteWebhookSubscription;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Domain;
using GhaylStack.Modules.Webhooks.Features.v1.DeleteWebhookSubscription;
using GhaylStack.Modules.Webhooks.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Webhooks.Tests.Acceptance;

public sealed class WebhookRemovalContractTests(ITestOutputHelper output)
{
    private const string Owner = "owner";
    private const string Other = "other";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ForeignAndAbsentIdentifiersHaveTheSamePublicFailureAndNeverSave()
    {
        var store = new Store();
        var data = await store.SeedAsync();
        var probe = new SaveProbe();
        await using var db = store.Open(Other, probe);
        var handler = new DeleteWebhookSubscriptionCommandHandler(dbContext: db);
        Assert.IsAssignableFrom<ICommandHandler<DeleteWebhookSubscriptionCommand>>(handler);
        var pending = Subscription();
        db.Subscriptions.Add(pending);
        foreach (var id in new[] { data.Active, data.Inactive, Guid.NewGuid() })
        {
            await ExpectMissingAsync(handler, id);
        }

        Assert.Equal(0, probe.Calls);
        Assert.Equal(EntityState.Added, db.Entry(pending).State);
        await store.ExpectOwnerAsync(data, data.Active, data.Inactive);
        await store.ExpectOtherAsync(data);
    }

    [Fact]
    public async Task RemovingBothStatesPersistsOnlyTheSelectedRemovalAndRetainsHistory()
    {
        var store = new Store();
        var data = await store.SeedAsync();
        await store.ExpectOwnerAsync(data, data.Active, data.Inactive);
        var probe = new SaveProbe();
        await using var db = store.Open(Owner, probe);
        var handler = new DeleteWebhookSubscriptionCommandHandler(db);
        var active = new DeleteWebhookSubscriptionCommand(Id: data.Active);
        var inactive = new DeleteWebhookSubscriptionCommand(Id: data.Inactive);

        Assert.Equal(Unit.Value, await handler.Handle(command: active, cancellationToken: Token));
        Assert.Equal(1, probe.Calls);
        await store.ExpectOwnerAsync(data, data.Inactive);
        await ExpectMissingAsync(handler, data.Active);
        Assert.Equal(1, probe.Calls);
        Assert.True(await db.Subscriptions.AnyAsync(x => x.Id == data.Inactive, Token));

        Assert.Equal(Unit.Value, await handler.Handle(inactive, Token));
        Assert.Equal(2, probe.Calls);
        await store.ExpectOwnerAsync(data);
        await store.ExpectOtherAsync(data);
        await using var fresh = store.Open(Owner, probe);
        await ExpectMissingAsync(new DeleteWebhookSubscriptionCommandHandler(fresh), data.Inactive);
        Assert.Equal(2, probe.Calls);
        Assert.Equal(data.Neighbor, (await db.Subscriptions.SingleAsync(Token)).Id);
    }

    [Fact]
    public async Task ValidatorRejectsAnEmptyIdWhileTheHandlerUsesOrdinaryVisibility()
    {
        var validator = new DeleteWebhookSubscriptionCommandValidator();
        var invalid = await validator.ValidateAsync(new DeleteWebhookSubscriptionCommand(Guid.Empty), Token);
        Assert.False(invalid.IsValid);
        Assert.Equal(nameof(DeleteWebhookSubscriptionCommand.Id), Assert.Single(invalid.Errors).PropertyName);
        var valid = await validator.ValidateAsync(new DeleteWebhookSubscriptionCommand(Guid.NewGuid()), Token);
        Assert.True(valid.IsValid);

        var probe = new SaveProbe();
        await using var db = new Store().Open(Owner, probe);
        var handler = new DeleteWebhookSubscriptionCommandHandler(db);
        await ExpectMissingAsync(handler, Guid.Empty);
        await ExpectMissingAsync(handler, Guid.Parse("11111111-2222-3333-4444-555555555555"));
        Assert.Equal(0, probe.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NoTrackingDefaultStillRemovesTheSubscription(bool alreadyTracked)
    {
        var store = new Store();
        var data = await store.SeedAsync();
        var save = new SaveProbe();
        await using var db = store.Open(Owner, noTracking: true, save);
        Assert.Equal(QueryTrackingBehavior.NoTracking, db.ChangeTracker.QueryTrackingBehavior);
        if (alreadyTracked)
        {
            var existing = await db.Subscriptions.AsTracking().SingleAsync(row => row.Id == data.Active, Token);
            Assert.Equal(EntityState.Unchanged, db.Entry(existing).State);
        }
        else
        {
            Assert.Empty(db.ChangeTracker.Entries<WebhookSubscription>());
        }

        var handler = new DeleteWebhookSubscriptionCommandHandler(db);
        try
        {
            var result = await handler.Handle(new DeleteWebhookSubscriptionCommand(data.Active), Token);
            Assert.Equal(Unit.Value, result);
        }
        finally
        {
            await using var check = store.Open(Owner);
            var visible = await check.Subscriptions.AnyAsync(row => row.Id == data.Active, Token);
            var history = await check.Deliveries.SingleAsync(Token);
            output.WriteLine($"NoTracking, already tracked={alreadyTracked}, saves={save.Calls}, still visible={visible}.");
            Assert.Equal(data.History, history.Id);
            Assert.Equal(data.Active, history.SubscriptionId);
            await store.ExpectOtherAsync(data);
        }

        Assert.Equal(1, save.Calls);
        await store.ExpectOwnerAsync(data, data.Inactive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationAtMaterializationDoesNotCommitAndAFreshContextCanRetry(bool noTracking)
    {
        var store = new Store();
        var data = await store.SeedAsync();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var events = new List<string>();
        var load = new MaterializationProbe(data.Active, () =>
        {
            events.Add("initialized/cancel");
            caller.Cancel();
        });
        var save = new SaveProbe();
        await using var db = store.Open(Owner, noTracking, load, save);
        db.ChangeTracker.Tracked += (_, args) =>
        {
            if (args.Entry.Entity is WebhookSubscription row && row.Id == data.Active)
            {
                events.Add($"tracked/{args.Entry.State}");
            }
        };
        db.ChangeTracker.StateChanged += (_, args) =>
        {
            if (args.Entry.Entity is WebhookSubscription row && row.Id == data.Active)
            {
                events.Add($"state/{args.NewState}");
            }
        };
        db.SavingChanges += (_, _) => events.Add("saving");

        var handler = new DeleteWebhookSubscriptionCommandHandler(db);
        var command = new DeleteWebhookSubscriptionCommand(data.Active);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await handler.Handle(command, caller.Token).ConfigureAwait(true));
        var states = db.ChangeTracker.Entries<WebhookSubscription>()
            .Where(entry => entry.Entity.Id == data.Active).Select(entry => entry.State.ToString()).DefaultIfEmpty("absent");
        output.WriteLine($"Default={db.ChangeTracker.QueryTrackingBehavior}, events={string.Join(" > ", events)}, " +
            $"save attempts={save.Calls}, final state={string.Join(", ", states)}, caller token={error.CancellationToken == caller.Token}.");
        Assert.Equal(1, load.Calls);
        Assert.True(caller.IsCancellationRequested);
        Assert.Equal(caller.Token, error.CancellationToken);
        Assert.InRange(save.Calls, 0, 1);
        if (save.Calls != 0)
        {
            Assert.Equal(caller.Token, await save.Entered.Task.WaitAsync(Timeout, Token));
        }

        await store.ExpectOwnerAsync(data, data.Active, data.Inactive);
        await store.ExpectOtherAsync(data);
        await using var fresh = store.Open(Owner);
        var retry = new DeleteWebhookSubscriptionCommandHandler(fresh);
        Assert.Equal(Unit.Value, await retry.Handle(command, Token));
        await store.ExpectOwnerAsync(data, data.Inactive);
        await store.ExpectOtherAsync(data);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NullCommandWinsEvenOverPreCancellation(bool canceled)
    {
        var read = new ReadProbe(() => throw new InvalidOperationException("Unexpected read."));
        var save = new SaveProbe();
        await using var db = new Store().Open(Owner, read, save);
        var handler = new DeleteWebhookSubscriptionCommandHandler(db);
        var error = await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await handler.Handle(null!, new CancellationToken(canceled)).ConfigureAwait(true));
        Assert.Equal("command", error.ParamName);
        Assert.Equal(0, read.Calls);
        Assert.Equal(0, save.Calls);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task PreCancellationStopsBeforeTheReadAndRetainsTheToken()
    {
        var store = new Store();
        var data = await store.SeedAsync();
        var read = new ReadProbe(() => throw new InvalidOperationException("Unexpected read."));
        var save = new SaveProbe();
        await using var db = store.Open(Owner, read, save);
        var handler = new DeleteWebhookSubscriptionCommandHandler(db);
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await canceled.CancelAsync();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await handler.Handle(new DeleteWebhookSubscriptionCommand(data.Active), canceled.Token).ConfigureAwait(true));
        Assert.Equal(canceled.Token, error.CancellationToken);
        Assert.Equal(0, read.Calls);
        Assert.Equal(0, save.Calls);
        Assert.Empty(db.ChangeTracker.Entries());
        await store.ExpectOwnerAsync(data, data.Active, data.Inactive);
    }

    [Fact]
    public async Task CancellationDuringQueryCompilationReachesTheProviderAndPreventsSaving()
    {
        var store = new Store();
        var data = await store.SeedAsync();
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var read = new ReadProbe(canceled.Cancel);
        var save = new SaveProbe();
        await using var db = store.Open(Owner, read, save);
        var handler = new DeleteWebhookSubscriptionCommandHandler(db);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await handler.Handle(new DeleteWebhookSubscriptionCommand(data.Inactive), canceled.Token).ConfigureAwait(true));
        Assert.Equal(canceled.Token, error.CancellationToken);
        Assert.Equal(1, read.Calls);
        Assert.Equal(0, save.Calls);
        Assert.Empty(db.ChangeTracker.Entries());
        await store.ExpectOwnerAsync(data, data.Active, data.Inactive);
    }

    [Fact]
    public async Task ProviderReadFailurePassesThroughWithoutAttemptingASave()
    {
        var store = new Store();
        var data = await store.SeedAsync();
        var failure = new InvalidOperationException("Synthetic read failure.");
        var read = new ReadProbe(() => throw failure);
        var save = new SaveProbe();
        await using var db = store.Open(Owner, read, save);
        var handler = new DeleteWebhookSubscriptionCommandHandler(db);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await handler.Handle(new DeleteWebhookSubscriptionCommand(data.Active), Token).ConfigureAwait(true));
        Assert.Same(failure, error);
        Assert.Equal(1, read.Calls);
        Assert.Equal(0, save.Calls);
        await store.ExpectOwnerAsync(data, data.Active, data.Inactive);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SaveIsAwaitedAndObservesTheSuppliedToken(bool cancel)
    {
        var store = new Store();
        var data = await store.SeedAsync();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new SaveProbe { WaitFor = release.Task };
        await using var db = store.Open(Owner, probe);
        var handler = new DeleteWebhookSubscriptionCommandHandler(db);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Token);
        async Task<Unit> DeleteAsync() =>
            await handler.Handle(new DeleteWebhookSubscriptionCommand(data.Active), caller.Token).ConfigureAwait(true);
        var pending = DeleteAsync();
        try
        {
            Assert.Equal(caller.Token, await probe.Entered.Task.WaitAsync(Timeout, Token));
            Assert.False(pending.IsCompleted);
            await store.ExpectOwnerAsync(data, data.Active, data.Inactive);
            if (cancel)
            {
                await caller.CancelAsync();
                var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(Timeout, Token));
                Assert.Equal(caller.Token, error.CancellationToken);
                Assert.True(pending.IsCanceled);
                await store.ExpectOwnerAsync(data, data.Active, data.Inactive);
            }
            else
            {
                release.SetResult();
                Assert.Equal(Unit.Value, await pending.WaitAsync(Timeout, Token));
                await store.ExpectOwnerAsync(data, data.Inactive);
            }

            Assert.Equal(1, probe.Calls);
        }
        finally
        {
            release.TrySetResult();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SaveFailureBubblesWithoutRetryOrACommit(bool concurrency)
    {
        var store = new Store();
        var data = await store.SeedAsync();
        DbUpdateException failure = concurrency
            ? new DbUpdateConcurrencyException("Synthetic conflict.")
            : new DbUpdateException("Synthetic save failure.");
        var save = new SaveProbe { WaitFor = Task.FromException(failure) };
        await using var db = store.Open(Owner, save);
        var handler = new DeleteWebhookSubscriptionCommandHandler(db);
        var actual = await Assert.ThrowsAnyAsync<DbUpdateException>(async () =>
            await handler.Handle(new DeleteWebhookSubscriptionCommand(data.Inactive), Token).ConfigureAwait(true));
        Assert.Same(failure, actual);
        Assert.Equal(1, save.Calls);
        await store.ExpectOwnerAsync(data, data.Active, data.Inactive);
        await store.ExpectOtherAsync(data);
    }

    private static async Task ExpectMissingAsync(DeleteWebhookSubscriptionCommandHandler handler, Guid id)
    {
        var error = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await handler.Handle(new DeleteWebhookSubscriptionCommand(id), Token).ConfigureAwait(false)).ConfigureAwait(false);
        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
        Assert.Equal("Webhooks.SubscriptionNotFound", error.MessageKey);
        Assert.Equal(typeof(WebhooksResources), error.ResourceSource);
        Assert.Equal(id, Assert.IsType<Guid>(Assert.Single(error.MessageArgs)));
        Assert.Empty(error.ErrorMessages);
        Assert.Equal($"Webhook subscription {id:D} was not found.", error.Message);
    }

    private static WebhookSubscription Subscription() =>
        WebhookSubscription.Create("https://receiver.example.invalid/tenant", ["example.created"], null);

    private sealed record Rows(Guid Active, Guid Inactive, Guid Neighbor, Guid Foreign, Guid History);

    private sealed class Store
    {
        private readonly InMemoryDatabaseRoot root = new();

        internal WebhookDbContext Open(string tenantId, params IInterceptor[] probes) =>
            Open(tenantId, noTracking: false, probes);

        internal WebhookDbContext Open(string tenantId, bool noTracking, params IInterceptor[] probes)
        {
            var tenant = new AppTenantInfo(tenantId, tenantId, tenantId);
            var scope = new MultiTenantContext<AppTenantInfo>(tenant);
            var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
            accessor.MultiTenantContext.Returns(scope);
            ((IMultiTenantContextAccessor)accessor).MultiTenantContext.Returns(scope);
            var host = Substitute.For<IHostEnvironment>();
            host.EnvironmentName.Returns(Environments.Development);
            var options = new DbContextOptionsBuilder<WebhookDbContext>()
                .UseInMemoryDatabase("subscriptions", root).AddInterceptors(probes);
            if (noTracking)
            {
                options.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
            }

            return new WebhookDbContext(accessor, options.Options, Options.Create(new DatabaseOptions()), host);
        }

        internal async Task<Rows> SeedAsync()
        {
            var owner = Open(Owner);
            await using var ownerLifetime = owner.ConfigureAwait(false);
            var active = Subscription();
            var inactive = Subscription();
            inactive.Deactivate();
            var neighbor = Subscription();
            owner.Subscriptions.AddRange(active, inactive, neighbor);
            var delivery = WebhookDelivery.Create(active.Id, "example.created", "{}", 1);
            delivery.RecordResult(202, true, null);
            owner.Deliveries.Add(delivery);
            await owner.SaveChangesAsync(Token).ConfigureAwait(false);
            var other = Open(Other);
            await using var otherLifetime = other.ConfigureAwait(false);
            var foreign = Subscription();
            other.Subscriptions.Add(foreign);
            await other.SaveChangesAsync(Token).ConfigureAwait(false);
            return new Rows(active.Id, inactive.Id, neighbor.Id, foreign.Id, delivery.Id);
        }

        internal async Task ExpectOwnerAsync(Rows data, params Guid[] remaining)
        {
            var owner = Open(Owner);
            await using var lifetime = owner.ConfigureAwait(false);
            var rows = await owner.Subscriptions.AsNoTracking().ToListAsync(Token).ConfigureAwait(false);
            Assert.Equal(remaining.Append(data.Neighbor).Order(), rows.Select(row => row.Id).Order());
            Assert.All(rows, row => Assert.Equal(row.Id != data.Inactive, row.IsActive));
            var history = Assert.Single(await owner.Deliveries.AsNoTracking().ToListAsync(Token).ConfigureAwait(false));
            Assert.Equal(data.History, history.Id);
            Assert.Equal(data.Active, history.SubscriptionId);
        }

        internal async Task ExpectOtherAsync(Rows data)
        {
            var other = Open(Other);
            await using var lifetime = other.ConfigureAwait(false);
            Assert.Equal(data.Foreign, (await other.Subscriptions.AsNoTracking().SingleAsync(Token).ConfigureAwait(false)).Id);
            Assert.Empty(await other.Deliveries.AsNoTracking().ToListAsync(Token).ConfigureAwait(false));
        }
    }

    private sealed class MaterializationProbe(Guid target, Action onLoad) : IMaterializationInterceptor
    {
        internal int Calls { get; private set; }

        public object InitializedInstance(MaterializationInterceptionData materializationData, object entity)
        {
            if (entity is WebhookSubscription row && row.Id == target)
            {
                Calls++;
                onLoad();
            }

            return entity;
        }
    }

    private sealed class ReadProbe(Action onRead) : IQueryExpressionInterceptor
    {
        internal int Calls { get; private set; }

        public Expression QueryCompilationStarting(Expression queryExpression, QueryExpressionEventData eventData)
        {
            Calls++;
            onRead();
            return queryExpression;
        }
    }

    private sealed class SaveProbe : SaveChangesInterceptor
    {
        internal int Calls { get; private set; }
        internal Task WaitFor { get; init; } = Task.CompletedTask;
        internal TaskCompletionSource<CancellationToken> Entered { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override InterceptionResult<int> SavingChanges(
            DbContextEventData eventData, InterceptionResult<int> result) =>
            throw new InvalidOperationException("Unexpected synchronous save.");

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Calls++;
            Entered.TrySetResult(cancellationToken);
            await WaitFor.WaitAsync(Timeout, cancellationToken).ConfigureAwait(false);
            return result;
        }
    }
}
