using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Auditing;

/// <summary>Collects audit events from both queues and delivers one batch at a time.</summary>
public sealed partial class AuditBackgroundWorker(
    ChannelAuditPublisher publisher,
    IAuditSink sink,
    IAuditDlqSink dlq,
    ILogger<AuditBackgroundWorker> logger,
    int batchSize = 200,
    int flushIntervalMs = 1000) : BackgroundService
{
    private const int AttemptLimit = 3;
    private const int RetryStepMs = 150;

    private static readonly Action<ILogger, int, int, Exception?> LogRetry =
        LoggerMessage.Define<int, int>(LogLevel.Warning, new EventId(1),
            "Audit write of {Count} events failed on attempt {Attempt}. Retrying.");

    private static readonly Action<ILogger, int, int, Exception?> LogExhausted =
        LoggerMessage.Define<int, int>(LogLevel.Error, new EventId(2),
            "Sending {Count} audit events to dead-letter storage after {Attempt} failed attempts.");

    private static readonly Action<ILogger, int, Exception?> LogDeadLetterFailure =
        LoggerMessage.Define<int>(LogLevel.Error, new EventId(3),
            "Dead-letter storage failed for {Count} audit events.");

    private static readonly Action<ILogger, Exception?> LogWorkerFailure =
        LoggerMessage.Define(LogLevel.Critical, new EventId(4),
            "The audit delivery worker stopped unexpectedly.");

    private readonly int _capacity = Math.Max(1, batchSize);
    private readonly TimeSpan _window = TimeSpan.FromMilliseconds(Math.Max(50, flushIntervalMs));

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var batch = await CollectAsync(stoppingToken).ConfigureAwait(false);
                if (batch is null)
                {
                    return;
                }

                stoppingToken.ThrowIfCancellationRequested();
                await DispatchAsync(batch, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown can interrupt collection, a write or a retry delay.
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            LogWorkerFailure(logger, null);
            throw;
        }
    }

    private async ValueTask<IReadOnlyList<AuditEnvelope>?> CollectAsync(CancellationToken stop)
    {
        List<AuditEnvelope>? items = null;
        long openedAt = 0;

        while (true)
        {
            stop.ThrowIfCancellationRequested();
            TimeSpan? remaining = null;
            if (items is not null)
            {
                remaining = _window - Stopwatch.GetElapsedTime(openedAt);
                if (remaining <= TimeSpan.Zero)
                {
                    break;
                }
            }

            // A readiness notification never reserves an item. Check priority
            // again here, even if the ordinary reader woke us first.
            if (publisher.SecurityReader.TryRead(out var item) || publisher.Reader.TryRead(out item))
            {
                if (items is null)
                {
                    openedAt = Stopwatch.GetTimestamp();
                    items = new List<AuditEnvelope>(Math.Min(_capacity, 256));
                }

                items.Add(item);
                if (items.Count == _capacity)
                {
                    break;
                }
            }
            else if (!await WaitForInputAsync(remaining, stop).ConfigureAwait(false))
            {
                break;
            }
        }

        // Retained references from a sink must remain stable across later batches.
        return items?.AsReadOnly();
    }

    private async ValueTask<bool> WaitForInputAsync(TimeSpan? remaining, CancellationToken stop)
    {
        using var wake = CancellationTokenSource.CreateLinkedTokenSource(stop);
        if (remaining is { } budget)
        {
            wake.CancelAfter((int)Math.Ceiling(budget.TotalMilliseconds));
        }

        var security = WaitForReaderAsync(publisher.SecurityReader, wake.Token);
        var ordinary = WaitForReaderAsync(publisher.Reader, wake.Token);
        var first = await Task.WhenAny(security, ordinary).ConfigureAwait(false);

        // A completed, empty channel yields false. In that case the other
        // channel can still supply an item, so keep its wait alive.
        if (!first.IsCompletedSuccessfully || await first.ConfigureAwait(false))
        {
            await wake.CancelAsync().ConfigureAwait(false);
        }

        var ready = await Task.WhenAll(security, ordinary).ConfigureAwait(false);
        stop.ThrowIfCancellationRequested();
        return ready[0] || ready[1];
    }

    private static async Task<bool> WaitForReaderAsync(
        ChannelReader<AuditEnvelope> reader,
        CancellationToken wake)
    {
        try
        {
            return await reader.WaitToReadAsync(wake).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (wake.IsCancellationRequested)
        {
            // The owner distinguishes shutdown from a deadline or peer wakeup.
            return false;
        }
    }

    private async Task DispatchAsync(IReadOnlyList<AuditEnvelope> batch, CancellationToken stop)
    {
        long startedAt = Stopwatch.GetTimestamp();
        try
        {
            for (int attempt = 1; attempt <= AttemptLimit; attempt++)
            {
                stop.ThrowIfCancellationRequested();
                try
                {
                    await sink.WriteAsync(batch, stop).ConfigureAwait(false);
                }
                catch (Exception error) when (IsWriteFailure(error, stop))
                {
                    AuditMeasurements.FlushFailed.Add(1, new KeyValuePair<string, object?>("attempt", attempt));
                    stop.ThrowIfCancellationRequested();
                    if (attempt == AttemptLimit)
                    {
                        break;
                    }

                    LogRetry(logger, batch.Count, attempt, null);
                    await Task.Delay(RetryStepMs * attempt, stop).ConfigureAwait(false);
                    continue;
                }

                AuditMeasurements.Flushed.Add(batch.Count);
                return;
            }

            LogExhausted(logger, batch.Count, AttemptLimit, null);
            await DeadLetterAsync(batch, stop).ConfigureAwait(false);
        }
        finally
        {
            AuditMeasurements.Duration.Record(Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds);
        }
    }

    private async Task DeadLetterAsync(IReadOnlyList<AuditEnvelope> batch, CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        try
        {
            await dlq.WriteAsync(batch, stop).ConfigureAwait(false);
        }
        catch (Exception error) when (IsWriteFailure(error, stop))
        {
            stop.ThrowIfCancellationRequested();
            LogDeadLetterFailure(logger, batch.Count, null);
            return;
        }

        AuditMeasurements.DeadLettered.Add(batch.Count);
    }

    private static bool IsWriteFailure(Exception error, CancellationToken stop) =>
        error is not OutOfMemoryException &&
        (error is not OperationCanceledException || !stop.IsCancellationRequested);
}
