using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.SendMessage;

public sealed class SendMessageCommandValidator : AbstractValidator<SendMessageCommand>
{
    private const int BodyLimit = 32_768;
    private const int AttachmentLimit = 10;

    public SendMessageCommandValidator(IStringLocalizer<ChatResources> localizer)
    {
        RuleFor(message => message.ChannelId).NotEmpty();
        RuleFor(message => message.Body)
            .NotEmpty()
            .WithMessage(_ => localizer["Validation.BodyOrAttachmentRequired"])
            .When(message => message.Attachments is null or { Count: 0 });
        RuleFor(message => message.Body).MaximumLength(BodyLimit);

        RuleFor(message => message.Attachments).NotNull();
        RuleFor(message => message.Attachments.Count)
            .LessThanOrEqualTo(AttachmentLimit)
            .When(message => message.Attachments is not null);
        RuleForEach(message => message.Attachments)
            .NotNull()
            .ChildRules(CheckAttachment);
    }

    private static void CheckAttachment(InlineValidator<SendMessageAttachmentInput> attachment)
    {
        attachment.RuleFor(file => file.Url).NotEmpty().MaximumLength(2048);
        attachment.RuleFor(file => file.ContentType).NotEmpty().MaximumLength(255);
        attachment.RuleFor(file => file.FileName).NotEmpty().MaximumLength(512);
        attachment.RuleFor(file => file.SizeBytes).GreaterThanOrEqualTo(0L);
    }
}
