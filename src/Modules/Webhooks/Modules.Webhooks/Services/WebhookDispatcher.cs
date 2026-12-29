using Hangfire;

namespace GhaylStack.Modules.Webhooks.Services;

public sealed class WebhookDispatcher(IBackgroundJobClient jobs) : IWebhookDispatcher
{
    public Task EnqueueAsync(
        string tenantId,
        Guid subscriptionId,
        string eventType,
        string payloadJson,
        CancellationToken cancellationToken = default)
    {
        Validate(tenantId, eventType, payloadJson);
        cancellationToken.ThrowIfCancellationRequested();

        // Hangfire supplies both context and cancellation when it starts the job.
        jobs.Enqueue<WebhookDispatchJob>(job => job.DispatchAsync(
            subscriptionId, tenantId, eventType, payloadJson, null, CancellationToken.None));
        return Task.CompletedTask;
    }

    internal static void Validate(string tenantId, string eventType, string payloadJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson);
    }
}
