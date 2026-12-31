using FluentValidation;
using GhaylStack.Modules.Tickets.Contracts.v1.Tickets;

namespace GhaylStack.Modules.Tickets.Features.v1.Tickets.AddTicketComment;

public sealed class AddTicketCommentCommandValidator : AbstractValidator<AddTicketCommentCommand>
{
    private const int MaxBodyCodeUnits = 8_192;

    public AddTicketCommentCommandValidator()
    {
        // An all-whitespace body can independently exceed the storage limit.
        RuleFor(comment => comment.Body).NotEmpty();
        RuleFor(comment => comment.Body).MaximumLength(MaxBodyCodeUnits);
    }
}
