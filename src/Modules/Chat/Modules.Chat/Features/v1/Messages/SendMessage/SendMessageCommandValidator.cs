using FluentValidation;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Features.v1.Validation;
using GhaylStack.Modules.Chat.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Chat.Features.v1.Validation
{
    internal static class ChatTextRules
    {
        internal const int BodyLimit = 32_768;

        // Keep presence and length together so rule-level cascade applies to the original field.
        internal static void Require<T>(IRuleBuilder<T, string> field, int maxLength)
        {
            field.NotEmpty().MaximumLength(maxLength);
        }
    }
}

namespace GhaylStack.Modules.Chat.Features.v1.Messages.SendMessage
{
    public sealed class SendMessageCommandValidator : AbstractValidator<SendMessageCommand>
    {
        public SendMessageCommandValidator(IStringLocalizer<ChatResources> localizer)
        {
            RuleFor(command => command.ChannelId).NotEmpty();
            ConfigureBody(localizer);
            ConfigureAttachments();
        }

        private void ConfigureBody(IStringLocalizer<ChatResources> localizer)
        {
            When(command => command.Attachments is null or { Count: 0 }, () =>
            {
                RuleFor(command => command.Body)
                    .NotEmpty()
                    .WithMessage(_ => localizer["Validation.BodyOrAttachmentRequired"].Value);
            });

            RuleFor(command => command.Body).MaximumLength(ChatTextRules.BodyLimit);
        }

        private void ConfigureAttachments()
        {
            RuleFor(command => command.Attachments).NotNull();
            When(command => command.Attachments is not null, () =>
            {
                RuleFor(command => command.Attachments.Count).LessThanOrEqualTo(10);
                RuleForEach(command => command.Attachments)
                    .NotNull()
                    .ChildRules(ConfigureMetadata);
            });
        }

        private static void ConfigureMetadata(InlineValidator<SendMessageAttachmentInput> attachment)
        {
            ChatTextRules.Require(attachment.RuleFor(file => file.Url), maxLength: 2048);
            ChatTextRules.Require(attachment.RuleFor(file => file.ContentType), maxLength: 255);
            ChatTextRules.Require(attachment.RuleFor(file => file.FileName), maxLength: 512);
            attachment.RuleFor(file => file.SizeBytes).GreaterThanOrEqualTo(0L);
        }
    }
}
