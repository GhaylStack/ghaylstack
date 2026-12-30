using System.Text;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;

namespace GhaylStack.Modules.Files.Domain.Events;

/// <summary>Records the processing outcome. Consumers still check availability and ownership before access.</summary>
public sealed record FileFinalizedDomainEvent(
    Guid FileAssetId,
    string OwnerType,
    Guid? OwnerId,
    FileAssetStatus FinalStatus,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
