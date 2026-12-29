namespace GhaylStack.Framework.Web.Realtime;

/// <summary>Returns only channels that the authenticated user may join in this scope.</summary>
public interface IUserChannelLookup
{
    ValueTask<IReadOnlyList<Guid>> ListMyChannelIdsAsync(
        string userId,
        CancellationToken cancellationToken = default);
}
