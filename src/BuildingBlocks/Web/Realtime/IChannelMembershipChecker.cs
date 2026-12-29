namespace GhaylStack.Framework.Web.Realtime;

/// <summary>Checks current chat membership within the caller's resolved tenant and organization.</summary>
public interface IChannelMembershipChecker
{
    ValueTask<bool> IsMemberAsync(
        Guid channelId,
        string userId,
        CancellationToken cancellationToken = default);
}
