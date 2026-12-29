namespace GhaylStack.Framework.Eventing.Abstractions;

public interface IIntegrationEvent
{
    Guid Id { get; }
    DateTime OccurredOnUtc { get; }
    string? TenantId { get; }
    string CorrelationId { get; }
    string Source { get; }
}

// The contract name and named argument @event are part of the public module API.
#pragma warning disable CA1711, CA1716
public interface IIntegrationEventHandler<in TEvent> where TEvent : IIntegrationEvent
{
    Task HandleAsync(TEvent @event, CancellationToken ct = default);
}

public interface IEventBus
{
    Task PublishAsync(IIntegrationEvent @event, CancellationToken ct = default);
    Task PublishAsync(IEnumerable<IIntegrationEvent> events, CancellationToken ct = default);
}

public interface IOutboxWriter
{
    Task AddAsync(IIntegrationEvent @event, CancellationToken ct = default);
}

public interface IEventSerializer
{
    string Serialize(IIntegrationEvent @event);
    IIntegrationEvent? Deserialize(string payload, string eventTypeName);
}
#pragma warning restore CA1711, CA1716
