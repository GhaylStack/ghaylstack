using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Persistence.Inteceptors;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;
using Xunit;

namespace GhaylStack.Framework.Tests.Persistence;

public sealed class PersistenceDomainEventTests
{
    [Fact]
    public async Task SnapshotIsClearedBeforeReentrantSaveAndSurvivesOneHandlerFailure()
    {
        var token = TestContext.Current.CancellationToken;
        var logger = Substitute.For<ILogger<DomainEventsInterceptor>>();
        logger.IsEnabled(LogLevel.Error).Returns(true);
        var publisher = new EventProbe();
        using var db = new EventStore(new DomainEventsInterceptor(publisher, logger));
        await db.InitializeAsync(token);
        var first = new Emitter { Id = 1 };
        var second = new Emitter { Id = 2 };
        first.Enqueue(1);
        first.Enqueue(2);
        second.Enqueue(3);
        db.AddRange(first, second);
        var cleared = false;
        publisher.Handle = async (item, cancellation) =>
        {
            if (item.Sequence == 1 && publisher.Seen.Count == 1)
            {
                cleared = first.DomainEvents.Count == 0 && second.DomainEvents.Count == 0;
                first.Enqueue(4);
                await db.SaveChangesAsync(cancellation).ConfigureAwait(false);
            }

            if (item.Sequence == 2)
            {
                throw new InvalidOperationException("Synthetic handler failure");
            }
        };

        (await db.SaveChangesAsync(token)).ShouldBe(2);
        cleared.ShouldBeTrue();
        publisher.Seen.ShouldBe([1, 4, 2, 3]);
        logger.ReceivedCalls().ShouldContain(call => call.GetMethodInfo().Name == nameof(ILogger.Log));
        (await db.SaveChangesAsync(token)).ShouldBe(0);
        publisher.Seen.Count.ShouldBe(4);
    }

    [Fact]
    public async Task FailedWriteDoesNotPublishOrClearPendingEvents()
    {
        var token = TestContext.Current.CancellationToken;
        var publisher = new EventProbe();
        using var db = new EventStore(new DomainEventsInterceptor(publisher, NullLogger<DomainEventsInterceptor>.Instance));
        await db.InitializeAsync(token);
        db.Add(new Emitter { Id = 1 });
        await db.SaveChangesAsync(token);
        db.ChangeTracker.Clear();
        var conflict = new Emitter { Id = 1 };
        conflict.Enqueue(1);
        db.Add(conflict);
        await Should.ThrowAsync<DbUpdateException>(() => db.SaveChangesAsync(token));
        publisher.Seen.ShouldBeEmpty();
        conflict.DomainEvents.Count.ShouldBe(1);
    }

    [Fact]
    public async Task HandlerCancellationPropagatesAfterTheWrite()
    {
        var token = TestContext.Current.CancellationToken;
        var publisher = new EventProbe
        {
            Handle = (_, cancellation) => throw new OperationCanceledException(cancellation)
        };
        using var db = new EventStore(new DomainEventsInterceptor(publisher, NullLogger<DomainEventsInterceptor>.Instance));
        await db.InitializeAsync(token);
        var row = new Emitter { Id = 1 };
        row.Enqueue(1);
        row.Enqueue(2);
        db.Add(row);
        await Should.ThrowAsync<OperationCanceledException>(() => db.SaveChangesAsync(token));
        publisher.Seen.ShouldBe([1]);
        db.ChangeTracker.Clear();
        (await db.Set<Emitter>().CountAsync(token)).ShouldBe(1);
    }

    [Fact]
    public async Task AuditCanRetryAfterActorResolutionFails()
    {
        var token = TestContext.Current.CancellationToken;
        var actor = Substitute.For<ICurrentUser>();
        actor.IsAuthenticated().Returns(_ => throw new InvalidOperationException("Synthetic interruption"), _ => false);
        using var db = new EventStore(new AuditableEntitySaveChangesInterceptor(actor, TimeProvider.System));
        await db.InitializeAsync(token);
        var row = new Emitter { Id = 1 };
        db.Add(row);
        await Should.ThrowAsync<InvalidOperationException>(() => db.SaveChangesAsync(token));
        (await db.SaveChangesAsync(token)).ShouldBe(1);
        row.CreatedOnUtc.ShouldBeGreaterThan(DateTimeOffset.UnixEpoch);
        row.CreatedBy.ShouldBeNull();
    }

    private sealed class EventStore(IInterceptor interceptor) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
            => optionsBuilder.UseSqlite("Data Source=:memory:").AddInterceptors(interceptor);

        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Emitter>().Ignore(row => row.DomainEvents);

        public async Task InitializeAsync(CancellationToken cancellationToken)
        {
            await Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    internal sealed class Emitter : IHasDomainEvents, IAuditableEntity
    {
        private readonly List<IDomainEvent> _events = [];
        public int Id { get; set; }
        public string? CreatedBy { get; set; }
        public DateTimeOffset CreatedOnUtc { get; set; }
        public string? LastModifiedBy { get; set; }
        public DateTimeOffset? LastModifiedOnUtc { get; set; }
        public IReadOnlyCollection<IDomainEvent> DomainEvents => _events;
        public void ClearDomainEvents() => _events.Clear();
        public void Enqueue(int sequence) => _events.Add(new Notification(sequence));
    }

    private sealed record Notification(int Sequence) : IDomainEvent
    {
        public Guid EventId { get; } = Guid.NewGuid();
        public DateTimeOffset OccurredOnUtc => DateTimeOffset.UnixEpoch;
        public string? CorrelationId => null;
        public string? TenantId => null;
    }

    private sealed class EventProbe : IPublisher
    {
        public List<int> Seen { get; } = [];
        public Func<Notification, CancellationToken, ValueTask>? Handle { get; set; }

        public ValueTask Publish<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
            where TNotification : INotification
            => Publish((object)notification, cancellationToken);

        public ValueTask Publish(object notification, CancellationToken cancellationToken = default)
        {
            var item = (Notification)notification;
            Seen.Add(item.Sequence);
            return Handle?.Invoke(item, cancellationToken) ?? ValueTask.CompletedTask;
        }
    }
}
