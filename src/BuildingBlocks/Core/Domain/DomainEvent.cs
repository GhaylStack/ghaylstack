namespace GhaylStack.Framework.Core.Domain;

public abstract record DomainEvent(
    Guid EventId,
    DateTimeOffset OccurredOnUtc,
    string? CorrelationId = null,
    string? TenantId = null) : IDomainEvent
{
    /// <summary>Supplies identity and UTC time while the caller supplies the payload and scope.</summary>
    public static T Create<T>(Func<Guid, DateTimeOffset, T> factory) where T : DomainEvent
    {
        ArgumentNullException.ThrowIfNull(factory);
        return factory(Guid.NewGuid(), DateTimeOffset.UtcNow);
    }
}
