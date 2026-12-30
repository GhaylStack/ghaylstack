using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Tickets.Domain;

public sealed class TicketComment : BaseEntity<Guid>, ISoftDeletable
{
    private TicketComment()
    {
    }

    public Guid TicketId { get; private set; }
    public Guid AuthorUserId { get; private set; }
    public string Body { get; private set; } = string.Empty;
    public DateTime CreatedAtUtc { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTimeOffset? DeletedOnUtc { get; private set; }
    public string? DeletedBy { get; private set; }

    internal static TicketComment Create(Guid ticketId, Guid authorUserId, string body, DateTime atUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(body);
        return new TicketComment
        {
            Id = Guid.CreateVersion7(),
            TicketId = ticketId,
            AuthorUserId = authorUserId,
            CreatedAtUtc = atUtc,
            Body = body.Trim(),
            IsDeleted = false,
            DeletedOnUtc = null,
            DeletedBy = null
        };
    }
}
