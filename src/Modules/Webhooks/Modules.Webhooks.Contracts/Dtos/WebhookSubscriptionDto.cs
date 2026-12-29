namespace GhaylStack.Modules.Webhooks.Contracts.Dtos;

public sealed class WebhookSubscriptionDto
{
    public Guid Id { get; init; }
    public string Url { get; init; } = string.Empty;
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1819", Justification = "The v1 subscription response exposes a string array.")]
    public string[] Events { get; init; } = [];
    public bool IsActive { get; init; }
    public DateTime CreatedAtUtc { get; init; }
}
