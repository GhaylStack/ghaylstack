using GhaylStack.Modules.Identity.Domain.Events;
using Mediator;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Events;

public sealed class SessionRevokedHandler(ILogger<SessionRevokedHandler> logger)
    : INotificationHandler<SessionRevokedEvent>
{
    private static readonly Action<ILogger, bool, bool, Exception?> Report = LoggerMessage.Define<bool, bool>(
        LogLevel.Information, new EventId(6104, "SessionRevoked"),
        "Session revoked. Actor recorded {HasActor}. Reason recorded {HasReason}.");

    public ValueTask Handle(SessionRevokedEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        cancellationToken.ThrowIfCancellationRequested();
        if (logger.IsEnabled(LogLevel.Information))
        {
            Report(logger, !string.IsNullOrWhiteSpace(notification.RevokedBy),
                !string.IsNullOrWhiteSpace(notification.Reason), null);
        }

        return ValueTask.CompletedTask;
    }
}
