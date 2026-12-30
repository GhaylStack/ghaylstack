using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.AddChannelMembers;

public sealed class AddChannelMembersCommandValidator : AbstractValidator<AddChannelMembersCommand>
{
    public AddChannelMembersCommandValidator()
    {
        RuleFor(command => command.ChannelId).NotEmpty();

        RuleFor(command => command.UserIds)
            .NotNull()
            .NotEmpty();

        ChannelRules.RequireUserId(RuleForEach(command => command.UserIds));
    }
}
