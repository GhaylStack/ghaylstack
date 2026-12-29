using System.Text;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Domain;
using Microsoft.Extensions.Logging;
using Polly;

namespace GhaylStack.Modules.Webhooks.Services;

public sealed partial class WebhookDeliveryService(
    IHttpClientFactory httpClientFactory,
    WebhookDbContext dbContext,
    ILogger<WebhookDeliveryService> logger) : IWebhookDeliveryService
{
    internal const string ClientName = "Webhooks";

    public async Task DeliverAsync(
        Guid subscriptionId,
        string url,
        string? signingSecret,
        string eventType,
        string payloadJson,
        CancellationToken ct = default)
    {
        var delivery = WebhookDelivery.Create(subscriptionId, eventType, payloadJson);
        await SendAndRecordAsync(delivery, url, signingSecret, httpClientFactory, dbContext, logger, ct)
            .ConfigureAwait(false);
    }

    internal static async Task SendAndRecordAsync(
        WebhookDelivery delivery,
        string url,
        string? secret,
        IHttpClientFactory clients,
        WebhookDbContext db,
        ILogger log,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        using var client = clients.CreateClient(ClientName);
        await SendAsync(client, delivery, url, secret, ct).ConfigureAwait(false);

        // A database error is independent of the transport outcome and must be visible to the caller.
        ct.ThrowIfCancellationRequested();
        db.Deliveries.Add(delivery);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        if (!delivery.Success)
        {
            DeliveryFailed(log, delivery.Id, delivery.AttemptCount, delivery.HttpStatusCode);
        }
    }

    private static async Task SendAsync(
        HttpClient client, WebhookDelivery delivery, string url, string? secret, CancellationToken ct)
    {
        if (!WebhookUrlGuard.IsHttpTarget(url) || delivery.EventType.Any(char.IsControl))
        {
            delivery.RecordResult(0, false, "Invalid webhook request.");
            return;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(delivery.PayloadJson, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("X-Webhook-Event", delivery.EventType);
        request.Headers.Add("X-Webhook-Delivery-Id", delivery.Id.ToString("D"));
        if (!string.IsNullOrEmpty(secret))
        {
            request.Headers.Add("X-Webhook-Signature", WebhookPayloadSigner.Sign(delivery.PayloadJson, secret));
        }

        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            var status = (int)response.StatusCode;
            delivery.RecordResult(status, response.IsSuccessStatusCode, response.IsSuccessStatusCode ? null : $"HTTP {status}");
        }
        catch (Exception failure) when (failure is HttpRequestException or IOException or OperationCanceledException
            or TimeoutException or ExecutionRejectedException)
        {
            ct.ThrowIfCancellationRequested();
            // Transport messages can contain the full target URI or data from the remote server.
            delivery.RecordResult(0, false, "Webhook transport failed.");
        }
    }

    [LoggerMessage(2, LogLevel.Warning, "Webhook delivery {DeliveryId}, attempt {Attempt}, failed with status {Status}.")]
    private static partial void DeliveryFailed(ILogger logger, Guid deliveryId, int attempt, int status);
}
