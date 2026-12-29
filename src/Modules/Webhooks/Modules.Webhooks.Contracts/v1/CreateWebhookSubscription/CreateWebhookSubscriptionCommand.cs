using GhaylStack.Framework.Shared.Auditing;
using Mediator;

namespace GhaylStack.Modules.Webhooks.Contracts.v1.CreateWebhookSubscription;

public sealed record CreateWebhookSubscriptionCommand(
    [property: AuditIgnore] string Url,
#pragma warning disable CA1819 // Positional v1 record deconstruction and binding require a string array.
    string[] Events,
#pragma warning restore CA1819
    [property: AuditIgnore] string? Secret)
    : ICommand<Guid>
{
    // Avoid leaking credentials when a diagnostic interpolates the request.
    public override string ToString() => nameof(CreateWebhookSubscriptionCommand);
}
