namespace GhaylStack.Framework.Web.Realtime;

/// <summary>Remove a user's active subscriptions after the membership change has committed.</summary>
public interface IRealtimeMembershipRevoker
{
    Task RemoveAsync(
        string tenantId,
        Guid channelId,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task RemoveAsync(
        string tenantId,
        Guid channelId,
        string userId,
        CancellationToken cancellationToken = default);
}
