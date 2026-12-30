using FluentValidation;

namespace GhaylStack.Modules.Chat.Features.v1;

internal static class ChatRuleExtensions
{
    internal static IRuleBuilderOptions<T, int> WithinChatPageSizeLimits<T>(this IRuleBuilder<T, int> rule)
        => rule.InclusiveBetween(1, 200);

    internal static IRuleBuilderOptions<T, string> RequiredReactionText<T>(this IRuleBuilder<T, string> rule)
        => rule.NotEmpty().MaximumLength(64);
}
