using System.Collections;

namespace GhaylStack.Framework.Core.Domain;

public abstract class BaseEntity<TId> : IEntity<TId>, IHasDomainEvents
{
    private readonly List<IDomainEvent> _pending = [];

    protected BaseEntity()
    {
        DomainEvents = new EventView(_pending);
    }

    public TId Id { get; protected set; } = default!;

    public IReadOnlyCollection<IDomainEvent> DomainEvents { get; }

    protected void AddDomainEvent(IDomainEvent @event) => _pending.Add(@event);

    public void ClearDomainEvents() => _pending.Clear();

    // List.AsReadOnly exposes the backing list through ICollection.SyncRoot.
    private sealed class EventView(List<IDomainEvent> pending) : IReadOnlyCollection<IDomainEvent>
    {
        public int Count => pending.Count;

        public IEnumerator<IDomainEvent> GetEnumerator() => pending.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
