using System.Globalization;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Domain;
using GhaylStack.Modules.Tickets.Localization;
using GhaylStack.Modules.Tickets.Sla;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.CreateTicket;

public sealed class CreateTicketCommandHandler(
    TicketsDbContext dbContext,
    ICurrentUser currentUser,
    TicketServiceLevels sla) : ICommandHandler<CreateTicketCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateTicketCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();

        var reporter = currentUser.IsAuthenticated() ? currentUser.GetUserId() : Guid.Empty;
        if (reporter == Guid.Empty)
        {
            const string key = "Tickets.ReporterRequired";
            throw new UnauthorizedException(key).Localized<TicketsResources>("Tickets.ReporterRequired");
        }

        var transaction = await sla.LockAsync(cancellationToken).ConfigureAwait(false);
        await using var lease = transaction.ConfigureAwait(false);

        // A deleted ticket still occupies its number in this tenant.
        var count = await dbContext.Tickets
            .IgnoreQueryFilters([QueryFilters.SoftDelete])
            .LongCountAsync(cancellationToken).ConfigureAwait(false);
        var number = "TK-" + checked(count + 1).ToString(CultureInfo.InvariantCulture);
        var ticket = Ticket.Create(number, command.Title, command.Description,
            command.Priority, reporter, command.AssignedToUserId, sla.Now);

        await sla.PinAsync(ticket, command.Category, cancellationToken).ConfigureAwait(false);
        if (ticket.SlaUnitId is Guid unit && ticket.AssignedToUserId is Guid assignee &&
            !await sla.EligibleAsync(assignee, unit, cancellationToken).ConfigureAwait(false))
        {
            throw new ForbiddenException();
        }

        dbContext.Tickets.Add(ticket);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return ticket.Id;
    }
}
