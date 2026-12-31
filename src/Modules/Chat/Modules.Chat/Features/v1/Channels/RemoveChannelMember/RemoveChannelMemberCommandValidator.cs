using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Features.v1.Validation;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.RemoveChannelMember;

public sealed class RemoveChannelMemberCommandValidator : AbstractValidator<RemoveChannelMemberCommand>
{
    public RemoveChannelMemberCommandValidator()
    {
        RuleFor(command => command.ChannelId).NotEmpty();
        ChatTextRules.Require(RuleFor(command => command.UserId), maxLength: 64);
    }
}
