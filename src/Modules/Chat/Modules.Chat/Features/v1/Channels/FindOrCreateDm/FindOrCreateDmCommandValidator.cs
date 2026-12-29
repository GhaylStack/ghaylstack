using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.FindOrCreateDm;

public sealed class FindOrCreateDmCommandValidator : AbstractValidator<FindOrCreateDmCommand>
{
    private const int MaximumRecipients = 8;

    public FindOrCreateDmCommandValidator()
    {
        RuleFor(thread => thread.UserIds).NotNull().NotEmpty();
        RuleFor(thread => thread.UserIds.Count)
            .InclusiveBetween(1, MaximumRecipients)
            .When(thread => thread.UserIds is not null);
        RuleForEach(thread => thread.UserIds).RequireUserId();
    }
}
