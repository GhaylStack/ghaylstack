namespace GhaylStack.Framework.Web.Realtime;

/// <summary>One instance per host. The caller supplies the full identity, including any tenant scope.</summary>
public sealed class PresenceTracker : IPresenceTracker
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, int> _counts = new(StringComparer.Ordinal);

    internal RealtimeSessions Sessions { get; } = new();

    public bool Connect(string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        lock (_gate)
        {
            int previous = _counts.GetValueOrDefault(userId);
            _counts[userId] = checked(previous + 1);
            return previous == 0;
        }
    }

    public bool Disconnect(string userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        lock (_gate)
        {
            if (!_counts.TryGetValue(userId, out int previous))
            {
                return false;
            }

            if (previous == 1)
            {
                return _counts.Remove(userId);
            }

            _counts[userId] = previous - 1;
            return false;
        }
    }

    public bool IsOnline(string userId)
    {
        lock (_gate)
        {
            return !string.IsNullOrWhiteSpace(userId) && _counts.ContainsKey(userId);
        }
    }

    public IReadOnlyDictionary<string, bool> GetStatus(IEnumerable<string> userIds)
    {
        ArgumentNullException.ThrowIfNull(userIds);

        // Enumerating a caller's iterator may execute arbitrary work. Only hold the lock for the snapshot.
        Dictionary<string, bool> snapshot = new(StringComparer.Ordinal);
        foreach (string id in userIds.Where(id => !string.IsNullOrWhiteSpace(id)))
        {
            snapshot.TryAdd(id, false);
        }

        lock (_gate)
        {
            foreach (string id in snapshot.Keys)
            {
                snapshot[id] = _counts.ContainsKey(id);
            }
        }

        return snapshot;
    }
}
