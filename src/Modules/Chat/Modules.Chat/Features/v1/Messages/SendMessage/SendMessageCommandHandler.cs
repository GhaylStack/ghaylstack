using System.Diagnostics;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Web.Realtime;
using GhaylStack.Modules.Chat.Authorization;
using GhaylStack.Modules.Chat.Contracts.Events;
using GhaylStack.Modules.Chat.Contracts.v1.Commands;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Domain;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using GhaylStack.Modules.Chat.Localization;
using GhaylStack.Modules.Chat.Services;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Contracts.v1.Queries;
using GhaylStack.Modules.Files.Contracts;
using Mediator;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Chat.Features.v1.Messages.SendMessage;

public sealed class SendMessageCommandHandler(
    ChatDbContext db, ICurrentUser currentUser, IHubContext<AppHub> hub, IMentionResolver mentionResolver, IEventBus eventBus)
    : ICommandHandler<SendMessageCommand, MessageDto>
{
    private const int AttachmentLimit = 10;
    private const int CleanScan = 1;
    private readonly IMediator? files;

    public SendMessageCommandHandler(ChatDbContext db, ICurrentUser currentUser, IHubContext<AppHub> hub,
        IMentionResolver mentionResolver, IEventBus eventBus, IMediator files)
        : this(db, currentUser, hub, mentionResolver, eventBus) => this.files = files;

    public async ValueTask<MessageDto> Handle(SendMessageCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        var action = new ChatAction(db, currentUser, hub, cancellationToken);
        if (cmd.Attachments is null or { Count: > AttachmentLimit } ||
            (cmd.Attachments.Count == 0 && string.IsNullOrWhiteSpace(cmd.Body)))
        {
            throw ChatAction.BadInput().Localized<SharedResources>("Error.BadRequest");
        }

        var saved = await action.PersistAsync(async ct =>
        {
            var channel = await action.ChannelAsync(cmd.ChannelId, ct).ConfigureAwait(false);
            ChannelAuthorization.RequireMember(channel, action.UserId);
            var parent = await ParentAsync(action, cmd, ct).ConfigureAwait(false);
            var body = cmd.Body?.Trim();
            var spans = await ResolveAsync(channel, action.UserId, body, ct).ConfigureAwait(false);
            var message = Message.Create(channel.Id, action.UserId, body, cmd.ParentMessageId, spans);
            foreach (var input in cmd.Attachments)
            {
                await AttachAsync(message, input, channel.IsPrivate, ct).ConfigureAwait(false);
            }

            parent?.IncrementReplyCount();
            channel.TouchLastMessage(message.CreatedAtUtc);
            db.Messages.Add(message);
            return (Message: message, channel.Name);
        }, cancellationToken).ConfigureAwait(false);

        var result = ChatMappers.ToDto(saved.Message);
        await Task.WhenAll(
            PublishMentionsAsync(action, saved.Message, saved.Name, cancellationToken),
            action.ChannelAudience(cmd.ChannelId).SendAsync("ChatMessageCreated", result, cancellationToken))
            .ConfigureAwait(false);
        return result;
    }

    private static async Task<Message?> ParentAsync(ChatAction action, SendMessageCommand cmd,
        CancellationToken cancellationToken)
    {
        if (cmd.ParentMessageId is not Guid id)
        {
            return null;
        }

        var parent = await action.Messages.AsTracking().SingleOrDefaultAsync(m => m.Id == id, cancellationToken)
            .ConfigureAwait(false) ?? throw new NotFoundException().Localized<ChatResources>("Chat.ParentMessageNotFound");
        if (parent.ChannelId != cmd.ChannelId)
        {
            throw ChatAction.BadInput("Chat.ParentMessageDifferentChannel").Localized<ChatResources>("Chat.ParentMessageDifferentChannel");
        }

        if (parent.ParentMessageId.HasValue)
        {
            throw ChatAction.BadInput("Chat.CannotReplyToReply").Localized<ChatResources>("Chat.CannotReplyToReply");
        }

        return parent;
    }

    private async Task<List<Message.ParsedMention>> ResolveAsync(ChatChannel channel, string author, string? body,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(body))
        {
            return [];
        }

        var matches = MentionParser.Parse(body);
        if (matches.Count == 0)
        {
            return [];
        }

        var names = matches.Select(m => m.Username).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var resolved = await mentionResolver.ResolveUserIdsAsync(names, cancellationToken).ConfigureAwait(false);
        var byName = resolved.ToLookup(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        var eligible = channel.Members.Select(m => m.UserId).ToHashSet(StringComparer.Ordinal);
        eligible.Remove(author);
        var spans = new List<Message.ParsedMention>(matches.Count);
        foreach (var match in matches)
        {
            var ids = byName[match.Username].Distinct(StringComparer.Ordinal).Take(2).ToArray();
            if (ids.Length == 1 && eligible.Contains(ids[0]) && match.StartIndex >= 0 && match.Length > 0 &&
                match.StartIndex <= body.Length - match.Length)
            {
                spans.Add(new Message.ParsedMention(ids[0], match.StartIndex, match.Length));
            }
        }

        return spans;
    }

    private async Task AttachAsync(Message message, SendMessageAttachmentInput input, bool privateChannel,
        CancellationToken cancellationToken)
    {
        if (input is null)
        {
            throw ChatAction.BadInput().Localized<SharedResources>("Error.BadRequest");
        }

        if (input.FileAssetId is not Guid id)
        {
            if (!Uri.TryCreate(input.Url, UriKind.Absolute, out var url) ||
                (url.Scheme != Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttp) ||
                url.UserInfo.Length > 0 || url.Query.Length > 0 || url.Fragment.Length > 0 ||
                input.Url.Any(char.IsControl) || input.Url.Contains('\\', StringComparison.Ordinal))
            {
                throw ChatAction.BadInput().Localized<SharedResources>("Error.BadRequest");
            }

            message.AddAttachment(null, url.AbsoluteUri, input.ContentType, input.FileName, input.SizeBytes);
            return;
        }

        var mediator = files ?? db.GetService<IMediator>();
        var asset = await mediator.Send(new GetFileMetadataQuery(id), cancellationToken).ConfigureAwait(false);
        if (asset is not { Status: FileAssetStatus.Available, DeletedOnUtc: null, ScanStatus: CleanScan } ||
            asset.Id != id || id == Guid.Empty || (privateChannel && asset.Visibility != Visibility.Private) ||
            asset.OwnerType != ChatChannelFileAccessPolicy.OwnerTypeName || asset.OwnerId != message.ChannelId ||
            !string.Equals(asset.CreatedByUserId, message.AuthorUserId, StringComparison.Ordinal))
        {
            throw new ForbiddenException().Localized<SharedResources>("Error.Forbidden");
        }

        var access = new FileAccessContext(id, asset.OwnerType, asset.OwnerId, asset.CreatedByUserId, (int)asset.Visibility);
        var policy = new ChatChannelFileAccessPolicy(db);
        if (!await policy.CanReadAsync(access, message.AuthorUserId, cancellationToken).ConfigureAwait(false) ||
            !await policy.CanAttachAsync(message.ChannelId, message.AuthorUserId, cancellationToken).ConfigureAwait(false))
        {
            throw new ForbiddenException().Localized<SharedResources>("Error.Forbidden");
        }

        // Keep the grant endpoint and the authoritative file details. Download grants expire and are user-specific.
        message.AddAttachment(id, $"/api/v1/files/{id:D}/url", asset.ContentType, asset.OriginalFileName, asset.SizeBytes);
    }

    private async Task PublishMentionsAsync(ChatAction action, Message message, string? channelName,
        CancellationToken cancellationToken)
    {
        if (message.Mentions.Count == 0)
        {
            return;
        }

        var mentioned = message.Mentions.Select(m => m.MentionedUserId).ToHashSet(StringComparer.Ordinal);
        var current = await action.Channels.AsNoTracking()
            .Where(c => c.Id == message.ChannelId && c.Members.Any(m => m.UserId == action.UserId))
            .SelectMany(c => c.Members).Where(m => mentioned.Contains(m.UserId)).Select(m => m.UserId)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        mentioned.IntersectWith(current);
        mentioned.Remove(action.UserId);
        if (mentioned.Count == 0)
        {
            return;
        }

        var trace = Activity.Current?.TraceId ?? default;
        var correlation = trace == default ? Guid.CreateVersion7().ToString("N") : trace.ToHexString();
        var preview = Preview(message.Body);

        var events = mentioned.Select(userId => new MentionedInChannelIntegrationEvent(
            Guid.CreateVersion7(), DateTime.UtcNow, action.TenantId, correlation, "Chat",
            message.ChannelId, channelName, message.Id, action.UserId, userId, preview)).ToArray();
        await eventBus.PublishAsync(events, cancellationToken).ConfigureAwait(false);
    }

    private static string Preview(string? body)
    {
        var text = (body ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        // Keep the preview boundary between Unicode scalars, even when a non-BMP character straddles it.
        var count = 0;
        var prefixLength = 0;
        foreach (var character in text.EnumerateRunes())
        {
            if (++count > 140)
            {
                return string.Concat(text.AsSpan(0, prefixLength), "…");
            }

            if (count < 140)
            {
                prefixLength += character.Utf16SequenceLength;
            }
        }

        return text;
    }
}
