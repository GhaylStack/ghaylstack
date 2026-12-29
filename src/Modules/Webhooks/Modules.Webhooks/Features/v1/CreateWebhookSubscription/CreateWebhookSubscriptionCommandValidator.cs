using FluentValidation;
using GhaylStack.Modules.Webhooks.Contracts.v1.CreateWebhookSubscription;
using GhaylStack.Modules.Webhooks.Localization;
using GhaylStack.Modules.Webhooks.Services;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Webhooks.Features.v1.CreateWebhookSubscription;

public sealed class CreateWebhookSubscriptionCommandValidator : AbstractValidator<CreateWebhookSubscriptionCommand>
{
    public CreateWebhookSubscriptionCommandValidator(IStringLocalizer<WebhooksResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        RuleFor(command => command.Url)
            .Cascade(CascadeMode.Stop)
            .Must(url => url is { Length: <= 2048 } && WebhookUrlGuard.IsHttpTarget(url))
            .WithMessage(_ => localizer["Validation.WebhookUrlInvalid"])
            .Must(WebhookUrlGuard.IsAllowedDestination)
            .WithMessage(_ => localizer["Validation.WebhookUrlBlockedTarget"]);

        RuleFor(command => command.Events)
            .Must(IsStorable)
            .WithMessage(_ => localizer["Validation.WebhookEventsRequired"]);
    }

    private static bool IsStorable(string[]? events)
    {
        if (events is not { Length: > 0 and <= 4096 })
        {
            return false;
        }

        // Include CSV separators in the field budget without constructing a second copy.
        var remaining = 4096 - events.Length + 1;
        foreach (var name in events)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length > remaining)
            {
                return false;
            }

            remaining -= name.Length;
        }

        return true;
    }
}
