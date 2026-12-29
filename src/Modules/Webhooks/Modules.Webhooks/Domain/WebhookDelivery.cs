using GhaylStack.Framework.Shared.Auditing;

namespace GhaylStack.Modules.Webhooks.Domain;

public sealed class WebhookDelivery
{
    private WebhookDelivery() { }

    public Guid Id { get; private set; }
    public Guid SubscriptionId { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    [AuditIgnore]
    public string PayloadJson { get; private set; } = string.Empty;
    public int AttemptCount { get; private set; }
    public DateTime AttemptedAtUtc { get; private set; }
    public int HttpStatusCode { get; private set; }
    public bool Success { get; private set; }
    public string? ErrorMessage { get; private set; }

    public static WebhookDelivery Create(
        Guid subscriptionId, string eventType, string payloadJson, int attemptNumber = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(attemptNumber, 1);
        ArgumentNullException.ThrowIfNull(eventType);
        ArgumentNullException.ThrowIfNull(payloadJson);

        return new()
        {
            Id = Guid.CreateVersion7(),
            AttemptedAtUtc = DateTime.UtcNow,
            AttemptCount = attemptNumber,
            SubscriptionId = subscriptionId,
            EventType = eventType,
            PayloadJson = payloadJson
        };
    }

    public void RecordResult(int statusCode, bool success, string? errorMessage)
    {
        HttpStatusCode = statusCode;
        Success = success;
        ErrorMessage = errorMessage;
    }
}
