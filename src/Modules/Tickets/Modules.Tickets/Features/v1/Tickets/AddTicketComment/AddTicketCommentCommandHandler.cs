using GhaylStack.Modules.Tickets.Sla;
using System.Net;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.AddTicketComment;

public sealed class AddTicketCommentCommandHandler(
    TicketsDbContext dbContext,
    ICurrentUser currentUser, TicketServiceLevels sla)
    : ICommandHandler<AddTicketCommentCommand, Guid>
{
    public async ValueTask<Guid> Handle(AddTicketCommentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var authorId = currentUser.GetUserId();
        if (authorId == Guid.Empty)
        {
            throw new CustomException(
                "Cannot post a comment without an authenticated author.",
                (IEnumerable<string>?)null,
                HttpStatusCode.Unauthorized)
                .Localized<TicketsResources>("Tickets.CommentAuthorRequired");
        }

        // Load the Comments collection up front so EF's change tracker detects the new TicketComment
        // (added via the aggregate) as an INSERT rather than missing it during change detection.
        await using var tx = await sla.LockAsync(cancellationToken).ConfigureAwait(false);
        var visible = await sla.VisibleAsync(cancellationToken).ConfigureAwait(false);
        var ticket = await visible
            .Include(t => t.Comments)
            .FirstOrDefaultAsync(t => t.Id == command.TicketId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new NotFoundException($"Ticket {command.TicketId} not found.")
                .Localized<TicketsResources>("Tickets.TicketNotFound", command.TicketId);

        var atUtc = sla.Now;
        var commentId = ticket.AddComment(authorId, command.Body, atUtc);
        await sla.RespondAsync(ticket, authorId, atUtc, cancellationToken).ConfigureAwait(false);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
        return commentId;
    }
}
