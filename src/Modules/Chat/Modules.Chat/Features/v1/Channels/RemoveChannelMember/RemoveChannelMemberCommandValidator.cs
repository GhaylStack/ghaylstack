using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.RemoveChannelMember;

public sealed class RemoveChannelMemberCommandValidator : AbstractValidator<RemoveChannelMemberCommand>
{
    public RemoveChannelMemberCommandValidator()
    {
        RuleFor(static command => command.ChannelId).NotEmpty();
        RuleFor(static command => command.UserId)
            .NotEmpty()
            .MaximumLength(64);
    }
}
