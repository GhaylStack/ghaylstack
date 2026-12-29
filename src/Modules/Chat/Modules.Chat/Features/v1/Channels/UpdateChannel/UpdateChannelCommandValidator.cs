using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.UpdateChannel;

public sealed class UpdateChannelCommandValidator : AbstractValidator<UpdateChannelCommand>
{
    public UpdateChannelCommandValidator()
    {
        RuleFor(channel => channel.ChannelId).NotEmpty();
        this.CheckDetails(channel => channel.Name, channel => channel.Description);
    }
}
