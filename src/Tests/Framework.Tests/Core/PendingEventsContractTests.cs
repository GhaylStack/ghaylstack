using GhaylStack.Framework.Core.Domain;
using Mediator;
using Xunit;

namespace GhaylStack.Framework.Tests.Core.Compatibility;

public sealed class PendingEventsContractTests
{
    private sealed class Journal : AggregateRoot<string>
    {
        public void Assign(string id) => Id = id;
        public void Append(IDomainEvent change) => AddDomainEvent(@event: change);
    }

    private sealed record Entry(Guid Id, DateTimeOffset Time) : DomainEvent(Id, Time);

    [Fact]
    public void FactoryPassesFreshIdentityAndUtcTimeOnceAndReturnsTheOriginalRecord()
    {
        int calls = 0;
        Entry? captured = null;
        DateTimeOffset before = DateTimeOffset.UtcNow;
        Entry first = DomainEvent.Create(factory: (id, time) =>
        {
            calls++;
            captured = new Entry(id, time) { CorrelationId = "request-8", TenantId = "tenant-a" };
            return captured;
        });
        DateTimeOffset after = DateTimeOffset.UtcNow;
        Entry second = DomainEvent.Create((id, time) => new Entry(id, time));

        Assert.Equal(1, calls);
        Assert.Same(captured, first);
        Assert.NotEqual(Guid.Empty, first.EventId);
        Assert.NotEqual(first.EventId, second.EventId);
        Assert.Equal(first.Id, first.EventId);
        Assert.Equal(first.Time, first.OccurredOnUtc);
        Assert.InRange(first.OccurredOnUtc, before, after);
        Assert.Equal(TimeSpan.Zero, first.OccurredOnUtc.Offset);
        Assert.Equal("request-8", first.CorrelationId);
        Assert.Equal("tenant-a", first.TenantId);
        Assert.Null(second.CorrelationId);
        Assert.Null(second.TenantId);
        Assert.IsAssignableFrom<INotification>(first);
    }

    [Fact]
    public void PositionalDeconstructionAndEqualityIncludeTenantAndCorrelation()
    {
        Guid id = Guid.NewGuid();
        DateTimeOffset time = DateTimeOffset.UnixEpoch;
        DomainEvent original = new Entry(id, time) { CorrelationId = "trace-3", TenantId = "tenant-a" };
        var (eventId, occurredOnUtc, correlationId, tenantId) = original;

        Assert.Equal(id, eventId);
        Assert.Equal(time, occurredOnUtc);
        Assert.Equal("trace-3", correlationId);
        Assert.Equal("tenant-a", tenantId);
        Assert.Equal(original, new Entry(id, time) { CorrelationId = correlationId, TenantId = tenantId });
        Assert.NotEqual(original, original with { TenantId = "tenant-b" });
        Assert.NotEqual(original, original with { CorrelationId = null });
    }

    [Fact]
    public void MissingOrFailingFactoryDoesNotProduceAnEvent()
    {
        Assert.Throws<ArgumentNullException>("factory", () => DomainEvent.Create<Entry>(null!));
        var failure = new InvalidOperationException("No payload.");
        int attempts = 0;
        var observed = Assert.Throws<InvalidOperationException>(() => DomainEvent.Create<Entry>((_, _) =>
        {
            attempts++;
            throw failure;
        }));

        Assert.Same(failure, observed);
        Assert.Equal(1, attempts);
    }

    [Fact]
    public void HeldViewTracksRepeatedEventsAndEntityLocalClearsAcrossBatches()
    {
        var first = new Journal();
        var second = new Journal();
        IEntity<object> covariant = first;
        IHasDomainEvents dispatch = first;
        var held = dispatch.DomainEvents;
        Assert.Null(covariant.Id);
        Assert.Empty(held);

        first.Assign("journal-a");
        second.Assign("journal-b");
        var change = new Entry(Guid.NewGuid(), DateTimeOffset.UnixEpoch) { TenantId = "tenant-a" };
        var other = new Entry(Guid.NewGuid(), DateTimeOffset.UnixEpoch) { TenantId = "tenant-b" };
        var later = new Entry(Guid.NewGuid(), DateTimeOffset.UnixEpoch) { TenantId = "tenant-a" };

        first.Append(change);
        second.Append(other);
        first.Append(later);
        first.Append(change);
        Assert.Collection(held,
            item => Assert.Same(change, item),
            item => Assert.Same(later, item),
            item => Assert.Same(change, item));
        var snapshot = held.ToArray();
        Assert.Equal(snapshot.Length, held.Count);
        var legacy = new List<object>();
        foreach (var item in (System.Collections.IEnumerable)held)
        {
            legacy.Add(item);
        }

        Assert.Equal(snapshot, legacy);

        dispatch.ClearDomainEvents();
        dispatch.ClearDomainEvents();
        Assert.Empty(held);
        Assert.Equal("journal-a", covariant.Id);
        Assert.Same(other, Assert.Single(second.DomainEvents));
        Assert.Equal([change, later, change], snapshot);

        first.Append(later);
        Assert.Same(later, Assert.Single(held));
    }

    [Fact]
    public void AnObserverCannotAlterTheEventSequence()
    {
        var journal = new Journal();
        var change = new Entry(Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        journal.Append(change);
        var held = journal.DomainEvents;

        if (held is ICollection<IDomainEvent> collection)
        {
            Assert.True(collection.IsReadOnly);
            Assert.Throws<NotSupportedException>(() => collection.Add(change));
            Assert.Throws<NotSupportedException>(() => collection.Remove(change));
            Assert.Throws<NotSupportedException>(collection.Clear);
        }

        if (held is System.Collections.ICollection legacy)
        {
            Assert.IsNotAssignableFrom<List<IDomainEvent>>(legacy.SyncRoot);
        }

        Assert.Same(change, Assert.Single(held));
    }
}
