using System.Diagnostics;
using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Auditing;

public sealed partial class AuditBackgroundWorker(
    ChannelAuditPublisher publisher,
    IAuditSink sink,
    IAuditDlqSink dlq,
    ILogger<AuditBackgroundWorker> logger,
    int batchSize = 200,
    int flushIntervalMs = 1000) : BackgroundService
{
    private const int Attempts = 3;
    private readonly int _batchLimit = Math.Max(batchSize, 1);
    private readonly TimeSpan _interval = TimeSpan.FromMilliseconds(Math.Max(flushIntervalMs, 50));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var batch = await GatherAsync(stoppingToken).ConfigureAwait(false);
                stoppingToken.ThrowIfCancellationRequested();
                await FlushAsync(batch, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stop does not acknowledge queued or in-flight records.
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            WorkerFault(logger);
            throw;
        }
    }

    private async Task<IReadOnlyList<AuditEnvelope>> GatherAsync(CancellationToken ct)
    {
        var rows = new List<AuditEnvelope>(Math.Min(_batchLimit, 1024));
        long started = 0;
        while (rows.Count < _batchLimit)
        {
            ct.ThrowIfCancellationRequested();
            var remaining = rows.Count == 0 ? Timeout.InfiniteTimeSpan : _interval - Stopwatch.GetElapsedTime(started);
            if (rows.Count != 0 && remaining <= TimeSpan.Zero)
            {
                break;
            }

            if (publisher.SecurityReader.TryRead(out var item) || publisher.Reader.TryRead(out item))
            {
                if (rows.Count == 0)
                {
                    started = Stopwatch.GetTimestamp();
                }

                rows.Add(item);
                continue;
            }

            await WaitForInputAsync(remaining, ct).ConfigureAwait(false);
        }

        // Pass one immutable view to the sink, all retries, and the dead-letter destination.
        return rows.AsReadOnly();
    }

    private async Task WaitForInputAsync(TimeSpan remaining, CancellationToken ct)
    {
        using var wake = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wake.CancelAfter(remaining);
        var priority = publisher.SecurityReader.WaitToReadAsync(wake.Token).AsTask();
        var normal = publisher.Reader.WaitToReadAsync(wake.Token).AsTask();
        await Task.WhenAny(priority, normal).ConfigureAwait(false);
        // Retire the other waiter before either reader is observed again.
        await wake.CancelAsync().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
    }

    private async Task FlushAsync(IReadOnlyList<AuditEnvelope> batch, CancellationToken ct)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            for (int attempt = 1; attempt <= Attempts; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    await sink.WriteAsync(batch, ct).ConfigureAwait(false);
                    AuditMeasurements.Flushed.Add(batch.Count);
                    return;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && ex is not OutOfMemoryException)
                {
                    AuditMeasurements.FlushFailed.Add(1, new KeyValuePair<string, object?>("attempt", attempt));
                    if (attempt == Attempts)
                    {
                        break;
                    }

                    Retrying(logger, batch.Count, attempt);
                    await Task.Delay(TimeSpan.FromMilliseconds(150 * attempt), ct).ConfigureAwait(false);
                }
            }

            Failed(logger, batch.Count);
            ct.ThrowIfCancellationRequested();
            try
            {
                await dlq.WriteAsync(batch, ct).ConfigureAwait(false);
                AuditMeasurements.DeadLettered.Add(batch.Count);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && ex is not OutOfMemoryException)
            {
                DeadLetterFailed(logger, batch.Count);
            }
        }
        finally
        {
            AuditMeasurements.Duration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Audit write of {Count} records failed on attempt {Attempt}. Retrying.")]
    private static partial void Retrying(ILogger logger, int count, int attempt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Audit write exhausted retries for {Count} records. Sending to the dead-letter sink.")]
    private static partial void Failed(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "The dead-letter sink failed for {Count} audit records.")]
    private static partial void DeadLetterFailed(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Critical, Message = "The audit delivery worker exited unexpectedly.")]
    private static partial void WorkerFault(ILogger logger);
}
