using GhaylStack.Modules.Identity.Domain.Events;
using Mediator;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Events;

public sealed class PasswordChangedHandler(ILogger<PasswordChangedHandler> logger)
    : INotificationHandler<PasswordChangedEvent>
{
    private static readonly Action<ILogger, bool, Exception?> Report = LoggerMessage.Define<bool>(
        LogLevel.Information, new EventId(6103, "PasswordChanged"),
        "Password changed. Reset flow {WasReset}.");

    public ValueTask Handle(PasswordChangedEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        cancellationToken.ThrowIfCancellationRequested();
        if (logger.IsEnabled(LogLevel.Information))
        {
            Report(logger, notification.WasReset, null);
        }

        return ValueTask.CompletedTask;
    }
}
