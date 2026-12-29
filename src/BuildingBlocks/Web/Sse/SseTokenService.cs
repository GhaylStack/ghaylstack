using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Caching.Distributed;
using StackExchange.Redis;

namespace GhaylStack.Framework.Web.Sse;

internal sealed class SseTokenService : ISseTokenService
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions TicketFormat = new() { PropertyNameCaseInsensitive = true };

    // Scopes sharing a cache also share its pending reads. Retiring a cache retires its guard.
    private static readonly ConditionalWeakTable<IDistributedCache, ConcurrentDictionary<Guid, byte>> Pending = new();
    private readonly IDistributedCache _cache;
    private readonly IConnectionMultiplexer? _redis;
    private readonly string _prefix;

    public SseTokenService(IDistributedCache cache)
        : this(cache, null, string.Empty)
    {
    }

    internal SseTokenService(IDistributedCache cache, IConnectionMultiplexer? redis, string prefix)
    {
        ArgumentNullException.ThrowIfNull(cache);
        _cache = cache;
        _redis = redis;
        _prefix = prefix;
    }

    public async Task<Guid> IssueAsync(string userId, string? tenantId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        Guid id = new(RandomNumberGenerator.GetBytes(16));
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new SsePrincipal(userId, tenantId));
        await _cache.SetAsync(Key(id), payload, new() { AbsoluteExpirationRelativeToNow = Lifetime }, cancellationToken)
            .ConfigureAwait(false);
        return id;
    }

    public async Task<SsePrincipal?> ConsumeAsync(Guid token, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pending = Pending.GetOrCreateValue(_cache);
        if (token == Guid.Empty || !pending.TryAdd(token, 0))
        {
            return null;
        }

        try
        {
            string key = Key(token);
            byte[]? payload = await _cache.GetAsync(key, cancellationToken).ConfigureAwait(false);
            if (payload is null)
            {
                return null;
            }

            if (_redis is not null)
            {
                // Keep the original cache format. Only a real, live ticket may allocate a replay marker.
                string marker = _prefix + "sse:spent:" + Convert.ToHexString(SHA256.HashData(token.ToByteArray()));
                bool won = await _redis.GetDatabase()
                    .StringSetAsync(marker, 1, Lifetime + Lifetime, When.NotExists)
                    .WaitAsync(cancellationToken).ConfigureAwait(false);
                if (!won)
                {
                    return null;
                }

                // The ticket might have expired while this worker was suspended before the atomic claim.
                payload = await _cache.GetAsync(key, cancellationToken).ConfigureAwait(false);
                if (payload is null)
                {
                    return null;
                }
            }

            await _cache.RemoveAsync(key, cancellationToken).ConfigureAwait(false);
            var principal = JsonSerializer.Deserialize<SsePrincipal>(payload, TicketFormat);
            return string.IsNullOrWhiteSpace(principal?.UserId) ? null : principal;
        }
        catch (JsonException)
        {
            return null;
        }
        finally
        {
            pending.TryRemove(token, out _);
        }
    }

    private static string Key(Guid token) => $"sse:tok:{token:N}";
}
