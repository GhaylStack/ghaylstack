using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Chat.Contracts.v1.DTOs;
using GhaylStack.Modules.Chat.Contracts.v1.Queries;
using GhaylStack.Modules.Chat.Data;
using GhaylStack.Modules.Chat.Domain;
using GhaylStack.Modules.Chat.Features.v1.Internal;
using Mediator;
using Microsoft.EntityFrameworkCore;
using System.Collections.ObjectModel;

namespace GhaylStack.Modules.Chat.Features.v1.Search;

public sealed class SearchMessagesQueryHandler(
    ChatDbContext db,
    ICurrentUser currentUser,
    IMediator mediator) : IQueryHandler<SearchMessagesQuery, ReadOnlyCollection<MessageDto>>
{
    public async ValueTask<ReadOnlyCollection<MessageDto>> Handle(SearchMessagesQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var userId = currentUser.GetUserId();
        if (userId == Guid.Empty)
        {
            throw new UnauthorizedException("no current user").Localized("Error.NoCurrentUser");
        }

        var tenantId = db.TenantInfo?.Id;
        if (string.IsNullOrEmpty(tenantId))
        {
            return ReadOnlyCollection<MessageDto>.Empty;
        }

        var member = userId.ToString();
        var page = await RankedPage(query, tenantId, member).ToArrayAsync(cancellationToken);
        if (page.Length == 0)
        {
            return ReadOnlyCollection<MessageDto>.Empty;
        }

        // Grants and channels may have changed since the ranked read.
        var survivors = await VisiblePage(tenantId, member, query.ChannelId, page)
            .ToDictionaryAsync(m => m.Id, cancellationToken);

        if (survivors.Count == 0)
        {
            return ReadOnlyCollection<MessageDto>.Empty;
        }

        // Hydration has no relevance order. Drop revoked hits without pulling in a later page.
        var ordered = new List<MessageDto>(survivors.Count);
        foreach (var id in page)
        {
            if (survivors.TryGetValue(id, out var message))
            {
                ordered.Add(message.ToDto());
            }
        }

        var resolved = await ChatAttachmentUrls.ResolveAsync(ordered, mediator, cancellationToken);
        return resolved.AsReadOnly();
    }

    private IQueryable<Message> VisiblePage(string tenantId, string userId, Guid? channelId, Guid[] page)
    {
        var channels = db.Channels
            .Where(c => !c.IsDeleted && EF.Property<string>(c, "TenantId") == tenantId)
            .Where(c => c.Members.Any(m => m.UserId == userId && EF.Property<string>(m, "TenantId") == tenantId));

        if (channelId is Guid requested)
        {
            channels = channels.Where(c => c.Id == requested);
        }

        var granted = channels.Select(c => c.Id);
        return db.Messages.AsNoTracking().AsSingleQuery()
            .Where(m => page.Contains(m.Id) && m.DeletedAtUtc == null)
            .Where(m => EF.Property<string>(m, "TenantId") == tenantId && granted.Contains(m.ChannelId))
            .Include(m => m.Attachments)
            .Include(m => m.Mentions)
            .Include(m => m.Reactions);
    }

    private IQueryable<Guid> RankedPage(SearchMessagesQuery query, string tenantId, string userId)
    {
        var size = Math.Clamp(query.PageSize, 1, 100);
        var offset = PaginationExtensions.GetOffset(Math.Max(1, query.Page), size);

        // BodyTsv is outside the EF model. Scope both sides of the membership join here.
        return db.Database.SqlQuery<Guid>($"""
            SELECT m."Id" AS "Value"
            FROM chat."Messages" AS m
            CROSS JOIN (
                SELECT websearch_to_tsquery('english', {query.Q}) AS term,
                       CAST({query.ChannelId} AS uuid) AS channel_filter
            ) AS q
            WHERE m."TenantId" = {tenantId}
              AND m."DeletedAtUtc" IS NULL
              AND (q.channel_filter IS NULL OR m."ChannelId" = q.channel_filter)
              AND m."ChannelId" IN (
                  SELECT c."Id"
                  FROM chat."Channels" AS c
                  JOIN chat."ChannelMembers" AS cm
                    ON cm."ChannelId" = c."Id" AND cm."TenantId" = c."TenantId"
                  WHERE c."TenantId" = {tenantId}
                    AND NOT c."IsDeleted"
                    AND cm."UserId" = {userId}
              )
              AND m."BodyTsv" @@ q.term
            ORDER BY ts_rank(m."BodyTsv", q.term) DESC, m."Id" DESC
            LIMIT {size} OFFSET {offset}
            """);
    }
}
