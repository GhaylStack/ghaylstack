using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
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
            throw new UnauthorizedException("Tickets.ReporterRequired")
                .Localized<TicketsResources>("Tickets.ReporterRequired");
        }

        await using var transaction = await sla.LockAsync(cancellationToken);

        // A deleted ticket still consumes its number within the tenant.
        var used = await dbContext.Tickets
            .IgnoreQueryFilters([QueryFilters.SoftDelete])
            .LongCountAsync(cancellationToken);
        var number = "TK-" + checked(used + 1).ToString(CultureInfo.InvariantCulture);
        var ticket = Ticket.Create(
            number,
            command.Title,
            command.Description,
            command.Priority,
            reporter,
            command.AssignedToUserId,
            sla.Now);

        await sla.PinAsync(ticket, command.Category, cancellationToken);
        if (ticket.SlaUnitId is Guid unit && ticket.AssignedToUserId is Guid owner &&
            !await sla.EligibleAsync(owner, unit, cancellationToken))
        {
            throw new ForbiddenException();
        }

        await dbContext.Tickets.AddAsync(ticket, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ticket.Id;
    }
}
