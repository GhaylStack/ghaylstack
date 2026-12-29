using System.Text.Json;
using GhaylStack.Framework.Eventing.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Eventing.Outbox;

public sealed partial class OutboxDispatcher(
    IOutboxStore outbox,
    IEventBus bus,
    IEventSerializer serializer,
    IOptions<EventingOptions> options,
    ILogger<OutboxDispatcher> logger)
{
    private readonly EventingOptions _settings = options?.Value ?? throw new ArgumentNullException(nameof(options));

    public async Task DispatchAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var batch = await outbox.ClaimBatchAsync(
            _settings.Batch, Guid.NewGuid().ToString("N"), _settings.ClaimDuration, ct).ConfigureAwait(false);
        if (batch.Count == 0)
        {
            return;
        }

        var errors = new DeliveryErrors();
        int complete = 0;
        int failed = 0;
        foreach (var message in batch)
        {
            ct.ThrowIfCancellationRequested();
            string? failure = await TryPublishAsync(message, ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            try
            {
                if (failure is null)
                {
                    await outbox.MarkAsProcessedAsync(message, ct).ConfigureAwait(false);
                    complete++;
                }
                else
                {
                    bool dead = failure is DeliveryFailure.UnknownEvent or DeliveryFailure.InvalidIdentity
                        || message.RetryCount >= _settings.Attempts - 1;
                    await outbox.MarkAsFailedAsync(message, failure, dead, ct).ConfigureAwait(false);
                    failed++;
                    PublicationFailed(logger, message.Id, failure, dead);
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                // A failed acknowledgement must never be mistaken for a failed publish.
                PersistenceFailed(logger, message.Id);
                errors.Record(ex);
            }
        }

        ct.ThrowIfCancellationRequested();
        BatchFinished(logger, batch.Count, complete, failed);
        errors.ThrowIfAny();
    }

    private async Task<string?> TryPublishAsync(OutboxMessage message, CancellationToken ct)
    {
        IIntegrationEvent? value;
        try
        {
            value = serializer.Deserialize(message.Payload, message.Type);
        }
        catch (JsonException)
        {
            return DeliveryFailure.InvalidPayload;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
        {
            return DeliveryFailure.Read;
        }

        if (value is null)
        {
            return DeliveryFailure.UnknownEvent;
        }

        if (message.TenantId is not null && !string.Equals(message.TenantId, value.TenantId, StringComparison.Ordinal))
        {
            return DeliveryFailure.InvalidIdentity;
        }

        ct.ThrowIfCancellationRequested();
        try
        {
            await bus.PublishAsync(value, ct).ConfigureAwait(false);
            return null;
        }
        catch (TimeoutException)
        {
            return DeliveryFailure.Timeout;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
        {
            return DeliveryFailure.Publish;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Outbox claimed {Claimed}, completed {Completed}, failed {Failed}.")]
    private static partial void BatchFinished(ILogger logger, int claimed, int completed, int failed);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Event {Id} failed. {Reason} Dead letter status {Dead}.")]
    private static partial void PublicationFailed(ILogger logger, Guid id, string reason, bool dead);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not persist the delivery result for event {Id}.")]
    private static partial void PersistenceFailed(ILogger logger, Guid id);
}
