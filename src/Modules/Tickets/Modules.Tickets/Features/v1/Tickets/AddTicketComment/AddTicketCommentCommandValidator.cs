using FluentValidation;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.AddTicketComment;

public sealed class AddTicketCommentCommandValidator : AbstractValidator<AddTicketCommentCommand>
{
    public AddTicketCommentCommandValidator()
    {
        ClassLevelCascadeMode = CascadeMode.Continue;
        RuleLevelCascadeMode = CascadeMode.Continue;

        RuleFor(comment => comment.Body)
            .NotEmpty()
            .MaximumLength(8_192);
    }
}
