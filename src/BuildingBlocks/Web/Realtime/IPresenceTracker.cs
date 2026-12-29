namespace GhaylStack.Framework.Web.Realtime;

/// <summary>Tracks opaque, ordinal identities on this host. A true mutation result means visibility changed.</summary>
public interface IPresenceTracker
{
    bool Connect(string userId);

    bool Disconnect(string userId);

    bool IsOnline(string userId);

    IReadOnlyDictionary<string, bool> GetStatus(IEnumerable<string> userIds);
}
