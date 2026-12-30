using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Catalog.Domain.Events;

/// <summary>The signed adjustment has already been applied to produce <c>NewStock</c>.</summary>
public sealed record ProductStockAdjustedDomainEvent(
    Guid ProductId,
    int OldStock,
    int NewStock,
    int Delta,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
