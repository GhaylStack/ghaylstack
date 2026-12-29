using GhaylStack.Modules.Identity.Domain.Events;
using Mediator;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Identity.Events;

public sealed class UserRoleAssignedHandler(ILogger<UserRoleAssignedHandler> logger)
    : INotificationHandler<UserRoleAssignedEvent>
{
    private static readonly Action<ILogger, int, Exception?> Report = LoggerMessage.Define<int>(
        LogLevel.Information, new EventId(6107, "UserRoleAssigned"),
        "Role assignment recorded. Role count {RoleCount}.");

    public ValueTask Handle(UserRoleAssignedEvent notification, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notification);
        cancellationToken.ThrowIfCancellationRequested();
        if (logger.IsEnabled(LogLevel.Information))
        {
            Report(logger, notification.AssignedRoles.Count, null);
        }

        return ValueTask.CompletedTask;
    }
}
