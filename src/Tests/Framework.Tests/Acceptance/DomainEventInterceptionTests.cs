using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Persistence.Inteceptors;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace GhaylStack.Framework.Tests.Acceptance;

public sealed class DomainEventInterceptionTests
{
    private readonly IPublisher _publisher = Substitute.For<IPublisher>();

    private DomainEventsInterceptor CreateInterceptor() =>
        new(_publisher, NullLogger<DomainEventsInterceptor>.Instance);

    [Fact]
    public async Task Missing_completion_payload_is_rejected_before_cancellation()
    {
        var interceptor = CreateInterceptor();
        var canceled = new CancellationToken(canceled: true);

        await Assert.ThrowsAsync<ArgumentNullException>("eventData",
            () => interceptor.SavedChangesAsync(null!, 7, canceled).AsTask());

        Assert.Empty(_publisher.ReceivedCalls());
    }

    [Theory]
    [InlineData(false, 17)]
    [InlineData(true, 0)]
    public async Task Missing_context_preserves_the_incoming_result_even_when_canceled(bool canceled, int incoming)
    {
        var completion = Completion(null);
        Assert.Null(completion.Context);

        int result = await CreateInterceptor().SavedChangesAsync(
            completion, incoming, new CancellationToken(canceled));

        Assert.Equal(incoming, result);
        Assert.Empty(_publisher.ReceivedCalls());
    }

    [Fact]
    public async Task Empty_tracked_queue_ignores_cancellation_and_leaves_detached_events_alone()
    {
        using var db = new ShippingContext();
        db.Add(new Parcel());
        var detached = new Parcel();
        var scan = detached.Scan();
        db.Add(detached).State = EntityState.Detached;

        int result = await CreateInterceptor().SavedChangesAsync(
            Completion(db), 9, new CancellationToken(canceled: true));

        Assert.Equal(9, result);
        Assert.Same(scan, Assert.Single(detached.DomainEvents));
        Assert.Empty(_publisher.ReceivedCalls());
    }

    [Fact]
    public async Task Cancellation_before_dispatch_preserves_the_original_queue_for_retry()
    {
        using var db = new ShippingContext();
        var parcel = db.Add(new Parcel()).Entity;
        var scan = parcel.Scan();
        var interceptor = CreateInterceptor();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await stop.CancelAsync();

        var error = await Assert.ThrowsAsync<OperationCanceledException>(
            () => interceptor.SavedChangesAsync(Completion(db), 8, stop.Token).AsTask());

        Assert.Equal(stop.Token, error.CancellationToken);
        Assert.Same(scan, Assert.Single(parcel.DomainEvents));
        Assert.Empty(_publisher.ReceivedCalls());

        var retry = TestContext.Current.CancellationToken;
        Assert.Equal(8, await interceptor.SavedChangesAsync(Completion(db), 8, retry));
        Assert.Empty(parcel.DomainEvents);
        AssertOnlyPublication(scan, retry);
    }

    [Fact]
    public async Task Cancellation_between_notifications_stops_dispatch_without_requeuing_the_batch()
    {
        using var db = new ShippingContext();
        var parcel = db.Add(new Parcel()).Entity;
        var first = parcel.Scan();
        parcel.Scan();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var deliveries = new CancelAfterDelivery(stop);
        var interceptor = new DomainEventsInterceptor(deliveries, NullLogger<DomainEventsInterceptor>.Instance);

        var error = await Assert.ThrowsAsync<OperationCanceledException>(
            () => interceptor.SavedChangesAsync(Completion(db), 1, stop.Token).AsTask());

        Assert.Equal(stop.Token, error.CancellationToken);
        Assert.Empty(parcel.DomainEvents);
        Assert.Equal(0, await interceptor.SavedChangesAsync(Completion(db), 0, TestContext.Current.CancellationToken));
        var observation = Assert.Single(deliveries.Observed);
        Assert.Same(first, observation.Event);
        Assert.Equal(stop.Token, observation.Token);
    }

    [Fact]
    public async Task Suppressed_write_still_dispatches_once_and_returns_the_substituted_count()
    {
        var token = TestContext.Current.CancellationToken;
        using var db = new ShippingContext(new SuppressFirstWrite(), CreateInterceptor());
        await db.Database.OpenConnectionAsync(token);
        await db.Database.EnsureCreatedAsync(token);
        var parcel = db.Add(new Parcel()).Entity;
        var scan = parcel.Scan();

        // EF invokes SavedChangesAsync even when an earlier interceptor skipped the write.
        Assert.Equal(23, await db.SaveChangesAsync(token));
        Assert.Equal(EntityState.Added, db.Entry(parcel).State);
        Assert.False(await db.Set<Parcel>().AnyAsync(token));
        Assert.Empty(parcel.DomainEvents);
        AssertOnlyPublication(scan, token);

        Assert.Equal(1, await db.SaveChangesAsync(token));
        Assert.True(await db.Set<Parcel>().AnyAsync(token));
        AssertOnlyPublication(scan, token);
    }

    private void AssertOnlyPublication(IDomainEvent expected, CancellationToken token)
    {
        var arguments = Assert.Single(_publisher.ReceivedCalls()).GetArguments();
        Assert.Same(expected, arguments[0]);
        Assert.Equal(token, Assert.IsType<CancellationToken>(arguments[1]));
    }

    private static SaveChangesCompletedEventData Completion(DbContext? context)
    {
        var options = Substitute.For<ILoggingOptions>();
        options.WarningsConfiguration.Returns(new WarningsConfiguration());
        var definition = new EventDefinition(options, CoreEventId.SaveChangesCompleted, LogLevel.Debug,
            nameof(CoreEventId.SaveChangesCompleted),
            static level => LoggerMessage.Define(level, CoreEventId.SaveChangesCompleted, "Save completed"));
        return new SaveChangesCompletedEventData(definition, static (_, _) => "Save completed",
            context!, entitiesSavedCount: 1);
    }

    private sealed class ShippingContext(params IInterceptor[] interceptors) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
            optionsBuilder.UseSqlite("Data Source=:memory:").AddInterceptors(interceptors);

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.Entity<Parcel>().Ignore(parcel => parcel.DomainEvents);
    }

    private sealed class CancelAfterDelivery(CancellationTokenSource stop) : IPublisher
    {
        public List<(object Event, CancellationToken Token)> Observed { get; } = [];

        public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification => Observe(notification, cancellationToken);

        public ValueTask Publish(object notification, CancellationToken cancellationToken = default) =>
            Observe(notification, cancellationToken);

        private ValueTask Observe(object message, CancellationToken token)
        {
            Observed.Add((message, token));
            return new ValueTask(stop.CancelAsync());
        }
    }

    private sealed class SuppressFirstWrite : SaveChangesInterceptor
    {
        private bool _suppressed;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (_suppressed)
            {
                return ValueTask.FromResult(result);
            }

            _suppressed = true;
            return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(23));
        }
    }

    private sealed record ParcelScanned(Guid EventId) : DomainEvent(EventId, DateTimeOffset.UnixEpoch);

    private sealed class Parcel : AggregateRoot<int>
    {
        public ParcelScanned Scan()
        {
            var scan = new ParcelScanned(Guid.NewGuid());
            AddDomainEvent(scan);
            return scan;
        }
    }
}
