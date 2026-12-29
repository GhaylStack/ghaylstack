using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Modules.Identity.Contracts.Events;
using GhaylStack.Modules.Identity.Domain.Events;
using Mediator;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Events;

public sealed class UserRegisteredHandler(IOutboxWriter outbox, ILogger<UserRegisteredHandler> logger)
    : INotificationHandler<UserRegisteredEvent>
{
    private static readonly Action<ILogger, Exception?> Report = LoggerMessage.Define(
        LogLevel.Information, new EventId(6110, "UserRegistered"), "Account registered.");

    public async ValueTask Handle(UserRegisteredEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        cancellationToken.ThrowIfCancellationRequested();
        Report(logger, null);

        var message = new UserRegisteredIntegrationEvent(
            notification.EventId,
            notification.OccurredOnUtc.UtcDateTime,
            notification.TenantId,
            notification.CorrelationId ?? notification.EventId.ToString("D"),
            nameof(UserRegisteredHandler),
            notification.UserId,
            notification.Email,
            notification.FirstName ?? string.Empty,
            notification.LastName ?? string.Empty);
        await outbox.AddAsync(message, cancellationToken).ConfigureAwait(false);
    }
}
