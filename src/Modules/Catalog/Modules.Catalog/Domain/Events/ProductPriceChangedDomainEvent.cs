using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Catalog.Domain.Events;

/// <summary>Both prices use the same currency and retain their original decimal precision.</summary>
public sealed record ProductPriceChangedDomainEvent(
    Guid ProductId,
    decimal OldAmount,
    decimal NewAmount,
    string Currency,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
