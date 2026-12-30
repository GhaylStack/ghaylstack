using System.Text;
using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Files.Domain.Events;

/// <summary>Attributes a logical deletion. Separate retention rules govern physical removal.</summary>
public sealed record FileSoftDeletedDomainEvent(
    Guid FileAssetId,
    string ActorUserId,
    Guid EventId,
    DateTimeOffset OccurredOnUtc)
    : DomainEvent(EventId, OccurredOnUtc)
{
    protected override bool PrintMembers(StringBuilder builder) => false;
}
