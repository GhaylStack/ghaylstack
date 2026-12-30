using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Catalog.Domain.Events;

/// <summary>The SKU and display name as recorded when the product entered the catalog.</summary>
public sealed record ProductCreatedDomainEvent(
    Guid ProductId,
    string Sku,
    string Name,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
