using GhaylStack.Modules.Identity.Contracts.Services;

namespace GhaylStack.Modules.Chat.Services;

public sealed class MentionResolver(IUserService users) : IMentionResolver
{
    public async Task<IReadOnlyDictionary<string, string>> ResolveUserIdsAsync(
        IReadOnlyCollection<string> usernames,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(usernames);
        var resolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (usernames.Count == 0)
        {
            return resolved;
        }

        var requested = usernames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var directory = await users.GetListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var user in directory)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (user.IsActive && !string.IsNullOrEmpty(user.UserName)
                && !string.IsNullOrEmpty(user.Id) && requested.Contains(user.UserName))
            {
                resolved[user.UserName] = user.Id;
            }
        }

        return resolved;
    }
}
