using GhaylStack.Modules.Tickets.Domain.Events;
using Mediator;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Tickets.Events;

/// <summary>Reports ticket deliveries without reading case content or advancing the workflow.</summary>
public sealed class TicketEventHandlers :
    INotificationHandler<TicketAssignedDomainEvent>,
    INotificationHandler<TicketCommentAddedDomainEvent>,
    INotificationHandler<TicketCreatedDomainEvent>,
    INotificationHandler<TicketStatusChangedDomainEvent>
{
    private static readonly Action<ILogger, string, Guid, Exception?> LogDelivery =
        LoggerMessage.Define<string, Guid>(
            LogLevel.Information,
            new EventId(1, nameof(TicketEventHandlers)),
            "Received {EventKind} for ticket {TicketId}");

    private readonly ILogger<TicketEventHandlers> _logger;

    public TicketEventHandlers(ILogger<TicketEventHandlers> logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
    }

    public ValueTask Handle(TicketAssignedDomainEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return Observe(nameof(TicketAssignedDomainEvent), notification.TicketId, cancellationToken);
    }

    public ValueTask Handle(TicketCommentAddedDomainEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return Observe(nameof(TicketCommentAddedDomainEvent), notification.TicketId, cancellationToken);
    }

    public ValueTask Handle(TicketCreatedDomainEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return Observe(nameof(TicketCreatedDomainEvent), notification.TicketId, cancellationToken);
    }

    public ValueTask Handle(TicketStatusChangedDomainEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        return Observe(nameof(TicketStatusChangedDomainEvent), notification.TicketId, cancellationToken);
    }

    private ValueTask Observe(string eventKind, Guid ticketId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LogDelivery(_logger, eventKind, ticketId, null);
        return ValueTask.CompletedTask;
    }
}
