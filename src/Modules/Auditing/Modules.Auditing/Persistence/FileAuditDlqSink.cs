using System.Globalization;
using System.Text.Json;
using GhaylStack.Modules.Auditing.Contracts;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Auditing.Persistence;

public sealed class FileAuditDlqSink(
    IHostEnvironment env,
    IAuditSerializer serializer,
    ILogger<FileAuditDlqSink> log,
    TimeProvider timeProvider) : IAuditDlqSink, IDisposable
{
    private readonly string _directory = Path.Combine(
        (env ?? throw new ArgumentNullException(nameof(env))).ContentRootPath, "audit-dlq");
    private readonly SemaphoreSlim _writer = new(1, 1);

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
            log.LogWarning("Cancelled dead-letter append of {Count} audit events", batch.Count);
            throw new OperationCanceledException(ct);
        }
        catch (Exception)
        {
            // Neither serializer exceptions nor operating system paths are safe diagnostic data.
            log.LogError("Failed to append {Count} audit events to dead-letter storage", batch.Count);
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
                stream.WriteByte((byte)'\n');
            }

            await stream.FlushAsync(ct);
            stream.Flush(flushToDisk: true);
        }
        catch
        {
            // Remove this attempt's partial lines without disturbing any earlier complete batches.
            stream.SetLength(start);
            stream.Flush(flushToDisk: true);
            throw;
        }
    }
}
