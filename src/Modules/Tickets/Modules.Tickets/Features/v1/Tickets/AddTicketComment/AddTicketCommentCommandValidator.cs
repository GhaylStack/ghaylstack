#nullable enable

using FluentValidation;
using GhaylStack.Framework.Web.Validation;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.AddTicketComment;

public sealed class AddTicketCommentCommandValidator : AbstractValidator<AddTicketCommentCommand>
{
    public AddTicketCommentCommandValidator() =>
        CommandFields.RequireText(this, static command => command.Body, maximumLength: 8192);
}
