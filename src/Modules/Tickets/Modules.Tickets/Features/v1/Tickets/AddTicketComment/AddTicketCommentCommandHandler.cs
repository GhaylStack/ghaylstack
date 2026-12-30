using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Localization;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;
using Microsoft.EntityFrameworkCore;
using System.Net;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.AddTicketComment;

public sealed class AddTicketCommentCommandHandler(
    TicketsDbContext dbContext,
    ICurrentUser currentUser,
    TicketServiceLevels sla) : ICommandHandler<AddTicketCommentCommand, Guid>
{
    public async ValueTask<Guid> Handle(AddTicketCommentCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var author = currentUser.GetUserId();
        if (author == Guid.Empty)
        {
            throw new CustomException("Cannot post a comment without an authenticated author.",
                errors: null, statusCode: HttpStatusCode.Unauthorized)
                .Localized<TicketsResources>("Tickets.CommentAuthorRequired");
        }

        await using var transaction = await sla.LockAsync(cancellationToken);
        var visible = await sla.VisibleAsync(cancellationToken);
        var ticket = await visible.AsTracking()
            .Include(t => t.Comments)
            .SingleOrDefaultAsync(t => t.Id == command.TicketId, cancellationToken)
            ?? throw new NotFoundException($"Ticket {command.TicketId} not found.")
                .Localized<TicketsResources>("Tickets.TicketNotFound", command.TicketId);

        // A qualifying response and the comment describe the same instant.
        var postedAt = sla.Now;
        var commentId = ticket.AddComment(author, command.Body, postedAt);
        await sla.RespondAsync(ticket, author, postedAt, cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return commentId;
    }
}
