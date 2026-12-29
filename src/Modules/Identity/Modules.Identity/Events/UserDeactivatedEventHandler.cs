using GhaylStack.Modules.Identity.Domain.Events;
using Mediator;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Events;

public sealed class UserDeactivatedHandler(ILogger<UserDeactivatedHandler> logger)
    : INotificationHandler<UserDeactivatedEvent>
{
    private static readonly Action<ILogger, bool, bool, Exception?> Report = LoggerMessage.Define<bool, bool>(
        LogLevel.Information, new EventId(6106, "UserDeactivated"),
        "Account deactivated. Actor recorded {HasActor}. Reason recorded {HasReason}.");

    public ValueTask Handle(UserDeactivatedEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        cancellationToken.ThrowIfCancellationRequested();
        if (logger.IsEnabled(LogLevel.Information))
        {
            Report(logger, !string.IsNullOrWhiteSpace(notification.DeactivatedBy),
                !string.IsNullOrWhiteSpace(notification.Reason), null);
        }

        return ValueTask.CompletedTask;
    }
}
