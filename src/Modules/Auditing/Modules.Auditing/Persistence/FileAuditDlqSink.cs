using System.Globalization;
using System.Text.Json;
using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Auditing.Persistence;

public sealed partial class FileAuditDlqSink(
    IHostEnvironment env,
    IAuditSerializer serializer,
    ILogger<FileAuditDlqSink> log,
    TimeProvider timeProvider) : IAuditDlqSink, IDisposable
{
    private readonly string _directory = Path.Combine(
        (env ?? throw new ArgumentNullException(nameof(env))).ContentRootPath, "audit-dlq");
    private readonly SemaphoreSlim _writer = new(1, 1);
    private static readonly ReadOnlyMemory<byte> Newline = new byte[] { (byte)'\n' };

    [LoggerMessage(6202, LogLevel.Warning, "Cancelled dead-letter append of {Count} audit events")]
    private static partial void AppendCancelled(ILogger logger, int count);

    [LoggerMessage(6203, LogLevel.Error, "Failed to append {Count} audit events to dead-letter storage")]
    private static partial void AppendRejected(ILogger logger, int count);

    public void Dispose() => _writer.Dispose();

    public async Task WriteAsync(IReadOnlyList<AuditEnvelope> batch, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (batch.Count == 0)
        {
            return;
        }

        string fileName;
        try
        {
            await _writer.WaitAsync(ct);
            try
            {
                var date = timeProvider.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                fileName = $"audit-dlq-{date}.jsonl";
                Directory.CreateDirectory(_directory);
                await AppendAsync(Path.Combine(_directory, fileName), batch, ct);
            }
            finally
            {
                _writer.Release();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            AppendCancelled(log, batch.Count);
            throw new OperationCanceledException(ct);
        }
        catch (Exception)
        {
            // Neither serializer exceptions nor operating system paths are safe diagnostic data.
            AppendRejected(log, batch.Count);
            throw new IOException("Audit dead-letter append failed.");
        }

        AuditingTelemetry.DeadLettered.Add(batch.Count);
        log.LogWarning("Appended {Count} audit events to audit-dlq/{FileName}", batch.Count, fileName);
    }

    private async Task AppendAsync(string path, IReadOnlyList<AuditEnvelope> batch, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write,
            FileShare.Read, bufferSize: 4096, useAsync: true);
        var start = stream.Seek(0, SeekOrigin.End);
        try
        {
            foreach (var entry in batch)
            {
                ct.ThrowIfCancellationRequested();
                var record = new
                {
                    entry.Id,
                    entry.OccurredAtUtc,
                    entry.ReceivedAtUtc,
                    EventType = entry.EventType.ToString(),
                    Severity = entry.Severity.ToString(),
                    entry.TenantId,
                    entry.UserId,
                    entry.UserName,
                    entry.TraceId,
                    entry.SpanId,
                    entry.CorrelationId,
                    entry.RequestId,
                    entry.Source,
                    Tags = entry.Tags.ToString(),
                    Payload = AuditPayloadMask.Serialize(serializer, entry)
                };
                await JsonSerializer.SerializeAsync(stream, record, cancellationToken: ct);
                await stream.WriteAsync(Newline, ct);
            }

            await stream.FlushAsync(ct);
            // FlushAsync drains the managed buffer. A durable batch also needs an OS storage barrier.
            RandomAccess.FlushToDisk(stream.SafeFileHandle);
        }
        catch
        {
            // Remove this attempt's partial lines without disturbing any earlier complete batches.
            stream.SetLength(start);
            RandomAccess.FlushToDisk(stream.SafeFileHandle);
            throw;
        }
    }
}
