using GhaylStack.Modules.Identity.Domain.Events;
using Mediator;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Events;

public sealed class UserActivatedHandler(ILogger<UserActivatedHandler> logger)
    : INotificationHandler<UserActivatedEvent>
{
    private static readonly Action<ILogger, bool, Exception?> Report = LoggerMessage.Define<bool>(
        LogLevel.Information, new EventId(6105, "UserActivated"),
        "Account activated. Actor recorded {HasActor}.");

    public ValueTask Handle(UserActivatedEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        cancellationToken.ThrowIfCancellationRequested();
        if (logger.IsEnabled(LogLevel.Information))
        {
            Report(logger, !string.IsNullOrWhiteSpace(notification.ActivatedBy), null);
        }

        return ValueTask.CompletedTask;
    }
}
