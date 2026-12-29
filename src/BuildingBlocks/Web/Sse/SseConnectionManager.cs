using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Framework.Web.Sse;

/// <summary>Each browser tab has its own bounded queue on the worker serving its stream.</summary>
public sealed partial class SseConnectionManager(ILogger<SseConnectionManager> logger)
{
    private sealed record Stream(string UserId, string? TenantId, Channel<SseEvent> Queue);

    private readonly ConcurrentDictionary<Guid, Stream> _streams = new();

    public int ActiveConnections => _streams.Count;

    public (Guid ConnectionId, ChannelReader<SseEvent> Reader) Connect(string userId, string? tenantId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        if (tenantId is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        }

        var queue = Channel.CreateBounded<SseEvent>(new BoundedChannelOptions(100)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
        });
        var stream = new Stream(userId, tenantId, queue);
        Guid id;
        do
        {
            id = Guid.NewGuid();
        }
        while (!_streams.TryAdd(id, stream));

        Opened(logger);
        return (id, queue.Reader);
    }

    public void Disconnect(Guid connectionId)
    {
        if (_streams.TryRemove(connectionId, out Stream? stream))
        {
            stream.Queue.Writer.TryComplete();
            Closed(logger);
        }
    }

    public int TrySend(string tenantId, string userId, SseEvent sseEvent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        return Deliver(_streams.Values.Where(s => s.TenantId == tenantId && s.UserId == userId), sseEvent);
    }

    /// <summary>Compatibility call. A subject found in more than one scope is ambiguous and receives nothing.</summary>
    public int TrySend(string userId, SseEvent sseEvent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        Stream[] recipients = [.. _streams.Values.Where(s => s.UserId == userId)];
        if (recipients.Length > 1 && recipients.Any(s => s.TenantId != recipients[0].TenantId))
        {
            return 0;
        }

        return Deliver(recipients, sseEvent);
    }

    public int Broadcast(string tenantId, SseEvent sseEvent)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return Deliver(_streams.Values.Where(s => s.TenantId == tenantId), sseEvent);
    }

    /// <summary>Reserved for explicitly authorized, non-tenant-specific announcements.</summary>
    public int BroadcastAll(SseEvent sseEvent) => Deliver(_streams.Values, sseEvent);

    private static int Deliver(IEnumerable<Stream> recipients, SseEvent sseEvent)
    {
        ArgumentNullException.ThrowIfNull(sseEvent);
        ArgumentException.ThrowIfNullOrWhiteSpace(sseEvent.EventType);
        ArgumentNullException.ThrowIfNull(sseEvent.Data);
        if (sseEvent.EventType.AsSpan().ContainsAny('\r', '\n', '\0') ||
            sseEvent.Id.AsSpan().ContainsAny('\r', '\n', '\0'))
        {
            throw new ArgumentException("SSE event names and IDs must be single fields.", nameof(sseEvent));
        }

        return recipients.Count(stream => stream.Queue.Writer.TryWrite(sseEvent));
    }

    [LoggerMessage(1, LogLevel.Debug, "Opened an SSE stream.")]
    private static partial void Opened(ILogger logger);

    [LoggerMessage(2, LogLevel.Debug, "Closed an SSE stream.")]
    private static partial void Closed(ILogger logger);
}
