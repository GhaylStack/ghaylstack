#nullable enable

using FluentValidation;
using GhaylStack.Framework.Web.Validation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;

namespace GhaylStack.Modules.Chat.Features.v1.Channels.RestoreChannel;

public sealed class RestoreChannelCommandValidator : AbstractValidator<RestoreChannelCommand>
{
    public RestoreChannelCommandValidator() =>
        CommandFields.RequireId(this, static command => command.ChannelId);
}
