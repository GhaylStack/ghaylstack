using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Sessions.GetTenantSessions;
using Mediator;

namespace GhaylStack.Modules.Identity.Features.v1.Sessions.GetTenantSessions;

public sealed class GetTenantSessionsQueryHandler(ISessionService sessionService)
    : IQueryHandler<GetTenantSessionsQuery, PagedResponse<UserSessionDto>>
{
    public async ValueTask<PagedResponse<UserSessionDto>> Handle(
        GetTenantSessionsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();

        var number = Math.Max(1, query.PageNumber);
        var size = query.PageSize is >= 1 and <= 200 ? query.PageSize : 50;
        var offset = (int)Math.Min(int.MaxValue, (number - 1L) * size);
        var (items, total) = await sessionService.GetTenantSessionsAsync(
            query.IncludeInactive, query.Search, offset, size, cancellationToken).ConfigureAwait(false);

        var pages = total / size + (total % size == 0 ? 0L : 1L);
        return new PagedResponse<UserSessionDto>
        {
            Items = items,
            TotalCount = total,
            PageNumber = number,
            PageSize = size,
            TotalPages = (int)Math.Min(pages, int.MaxValue)
        };
    }
}
