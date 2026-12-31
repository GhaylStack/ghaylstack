using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.SendMessage;

public sealed class SendMessageCommandValidator : AbstractValidator<SendMessageCommand>
{
    public SendMessageCommandValidator(IStringLocalizer<ChatResources> localizer)
    {
        RuleFor(command => command.ChannelId).NotEmpty();

        RuleFor(command => command.Body)
            .NotEmpty()
            .WithMessage(_ => localizer["Validation.BodyOrAttachmentRequired"].Value)
            .When(command => command.Attachments is null or { Count: 0 });
        RuleFor(command => command.Body).MaximumLength(32768);

        RuleFor(command => command.Attachments).NotNull();
        RuleFor(command => command.Attachments.Count)
            .LessThanOrEqualTo(10)
            .When(command => command.Attachments is not null);

        RuleForEach(command => command.Attachments)
            .NotNull()
            .ChildRules(attachment =>
            {
                attachment.RuleFor(file => file.Url).NotEmpty().MaximumLength(2048);
                attachment.RuleFor(file => file.ContentType).NotEmpty().MaximumLength(255);
                attachment.RuleFor(file => file.FileName).NotEmpty().MaximumLength(512);
                attachment.RuleFor(file => file.SizeBytes).GreaterThanOrEqualTo(0L);
            });
    }
}
