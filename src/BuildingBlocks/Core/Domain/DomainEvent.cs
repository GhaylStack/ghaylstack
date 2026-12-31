#nullable enable

using System;

namespace GhaylStack.Framework.Core.Domain;

/// <summary>Shared event metadata, preserved as supplied by the derived record.</summary>
public abstract record class DomainEvent(
    Guid EventId,
    DateTimeOffset OccurredOnUtc,
    string? CorrelationId = null,
    string? TenantId = null) : IDomainEvent
{
    /// <summary>Supplies a fresh ID and the current UTC time to the factory and returns its result unchanged.</summary>
    public static T Create<T>(Func<Guid, DateTimeOffset, T> factory)
        where T : DomainEvent
    {
        ArgumentNullException.ThrowIfNull(factory);

        return factory(Guid.NewGuid(), TimeProvider.System.GetUtcNow());
    }
}
