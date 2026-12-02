using GhaylStack.Modules.Tickets.Contracts.Dtos;
using Mediator;

namespace GhaylStack.Modules.Tickets.Contracts.v1.Tickets;

public sealed record GetTicketByIdQuery(Guid TicketId) : IQuery<TicketDto>;
