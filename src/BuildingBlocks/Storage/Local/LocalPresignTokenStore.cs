using System.Security.Cryptography;

namespace GhaylStack.Framework.Storage.Local;

public sealed record LocalPresignToken(string StorageKey, string ContentType, long MaxBytes, DateTimeOffset ExpiresAt);

public sealed class LocalPresignTokenStore
{
    private readonly LocalGrants<LocalPresignToken> _store = new();

    public string Issue(string storageKey, string contentType, long maxBytes, TimeSpan ttl) =>
        Issue(storageKey, contentType, maxBytes, ttl, out _);

    internal string Issue(string storageKey, string contentType, long maxBytes, TimeSpan ttl,
        out DateTimeOffset expiresAt)
    {
        expiresAt = DateTimeOffset.UtcNow.Add(ttl);
        return _store.Issue(new LocalPresignToken(storageKey, contentType, maxBytes, expiresAt), expiresAt);
    }

    public LocalPresignToken? Consume(string token) => _store.Read(token, consume: true);
}

/// <summary>Bounded process-local grants. Downloads can be resumed. Uploads are consumed atomically.</summary>
internal sealed class LocalGrants<T> where T : class
{
    private const int Capacity = 65_536;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (T Value, DateTimeOffset ExpiresAt)> _grants = new(StringComparer.Ordinal);
    private readonly SortedSet<(DateTimeOffset ExpiresAt, string Token)> _expiry = [];

    internal string Issue(T grant, DateTimeOffset expiresAt)
    {
        lock (_gate)
        {
            Reap(DateTimeOffset.UtcNow);
            if (_grants.Count >= Capacity)
            {
                throw new InvalidOperationException("The local grant store is full.");
            }

            var token = RandomNumberGenerator.GetHexString(64, lowercase: true);
            _grants.Add(token, (grant, expiresAt));
            _expiry.Add((expiresAt, token));
            return token;
        }
    }

    internal T? Read(string? token, bool consume)
    {
        if (token is not { Length: 64 })
        {
            return null;
        }

        lock (_gate)
        {
            Reap(DateTimeOffset.UtcNow);
            if (!_grants.TryGetValue(token, out var grant))
            {
                return null;
            }

            if (consume)
            {
                _grants.Remove(token);
                _expiry.Remove((grant.ExpiresAt, token));
            }

            return grant.Value;
        }
    }

    private void Reap(DateTimeOffset now)
    {
        while (_expiry.Count > 0 && _expiry.Min.ExpiresAt <= now)
        {
            var next = _expiry.Min;
            _grants.Remove(next.Token);
            _expiry.Remove(next);
        }
    }
}
