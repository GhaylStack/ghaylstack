using System.Linq.Expressions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1;

internal static class CatalogPages
{
    internal static IOrderedQueryable<T> Sort<T, TKey>(
        this IQueryable<T> rows, Expression<Func<T, TKey>> key, bool descending) =>
        descending ? rows.OrderByDescending(key) : rows.OrderBy(key);

    internal static async Task<PagedResponse<TDto>> ReadPageAsync<T, TDto>(
        this IOrderedQueryable<T> rows,
        int pageNumber,
        int pageSize,
        int defaultSize,
        Func<T, TDto> map,
        CancellationToken cancellationToken)
    {
        var number = Math.Max(1, pageNumber);
        var size = pageSize is >= 1 and <= 200 ? pageSize : defaultSize;
        var offset = PaginationExtensions.GetOffset(number, size);
        var total = await rows.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var page = await rows.Skip(offset).Take(size).ToListAsync(cancellationToken).ConfigureAwait(false);

        return new PagedResponse<TDto>
        {
            PageNumber = number,
            PageSize = size,
            Items = page.ConvertAll(item => map(item)),
            TotalCount = total,
            TotalPages = checked((int)Math.Ceiling((decimal)total / size))
        };
    }
}
