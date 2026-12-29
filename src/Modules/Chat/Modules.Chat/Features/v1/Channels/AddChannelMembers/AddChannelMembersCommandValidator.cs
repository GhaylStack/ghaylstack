using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.AddChannelMembers;

public sealed class AddChannelMembersCommandValidator : AbstractValidator<AddChannelMembersCommand>
{
    public AddChannelMembersCommandValidator()
    {
        RuleFor(members => members.ChannelId).NotEmpty();
        RuleFor(members => members.UserIds).NotNull().NotEmpty();
        RuleForEach(members => members.UserIds).RequireUserId();
    }
}
