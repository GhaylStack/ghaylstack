#nullable enable

using FluentValidation;
using GhaylStack.Framework.Web.Validation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.UnpinMessage;

public sealed class UnpinMessageCommandValidator : AbstractValidator<UnpinMessageCommand>
{
    public UnpinMessageCommandValidator() =>
        CommandFields.RequireId(this, static command => command.MessageId);
}
