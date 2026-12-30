using FluentValidation;
using GhaylStack.Modules.Notifications.Contracts.v1.Commands;

namespace GhaylStack.Modules.Notifications.Features.v1.MarkNotificationRead;

public sealed class MarkNotificationReadCommandValidator : AbstractValidator<MarkNotificationReadCommand>
{
    public MarkNotificationReadCommandValidator()
    {
        RuleFor(static command => command.NotificationId).NotEmpty();
    }
}
