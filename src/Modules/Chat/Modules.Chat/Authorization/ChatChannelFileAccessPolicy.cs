using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using GhaylStack.Modules.Files.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Chat.Authorization;

public sealed class ChatChannelFileAccessPolicy(ChatDbContext db) : IFileAccessPolicy
{
    public const string OwnerTypeName = "ChatChannel";

    public string OwnerType => OwnerTypeName;

    // Public channel discovery never grants anonymous access to message files.
    bool IFileAccessPolicy.RequiresPrivateFiles => true;

    public Task<bool> CanAttachAsync(Guid? ownerId, string currentUserId, CancellationToken cancellationToken)
    {
        if (ownerId is not Guid channelId || string.IsNullOrEmpty(currentUserId))
        {
            return Task.FromResult(false);
        }

        return db.Channels.ForMember(currentUserId).AnyAsync(c => c.Id == channelId, cancellationToken);
    }

    public Task<bool> CanReadAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        return CanAttachAsync(context.OwnerId, currentUserId, cancellationToken);
    }

    public Task<bool> CanDeleteAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(!string.IsNullOrEmpty(currentUserId)
            && string.Equals(currentUserId, context.CreatedByUserId, StringComparison.Ordinal));
    }
}
