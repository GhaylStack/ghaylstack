#nullable enable

using FluentValidation;
using GhaylStack.Framework.Web.Validation;
using GhaylStack.Modules.Notifications.Contracts.v1.Commands;

namespace GhaylStack.Modules.Notifications.Features.v1.MarkNotificationRead;

public sealed class MarkNotificationReadCommandValidator : AbstractValidator<MarkNotificationReadCommand>
{
    public MarkNotificationReadCommandValidator() =>
        CommandFields.RequireId(this, static command => command.NotificationId);
}
