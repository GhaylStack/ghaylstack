namespace GhaylStack.Modules.Webhooks.Services;

public interface IWebhookDispatcher
{
    Task EnqueueAsync(
        string tenantId,
        Guid subscriptionId,
        string eventType,
        string payloadJson,
        CancellationToken cancellationToken = default);
}
