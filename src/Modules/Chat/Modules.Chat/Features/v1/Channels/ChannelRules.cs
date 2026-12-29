using System.Linq.Expressions;
using FluentValidation;

namespace GhaylStack.Modules.Chat.Features.v1.Channels;

internal static class ChannelRules
{
    internal static void CheckDetails<T>(
        this AbstractValidator<T> channel,
        Expression<Func<T, string>> name,
        Expression<Func<T, string?>> description)
    {
        channel.RuleFor(name).NotEmpty().MaximumLength(200);
        channel.RuleFor(description).MaximumLength(2000);
    }

    internal static void RequireUserId<T>(this IRuleBuilderInitialCollection<T, string> member) =>
        member.NotEmpty().MaximumLength(64);
}
