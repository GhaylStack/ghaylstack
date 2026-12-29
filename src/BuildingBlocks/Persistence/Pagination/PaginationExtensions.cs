using GhaylStack.Framework.Shared.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Framework.Persistence;

public static class PaginationExtensions
{
    public static int GetOffset(int pageNumber, int pageSize)
        => (int)Math.Min(Offset(pageNumber, pageSize), int.MaxValue);

    public static async Task<PagedResponse<T>> ToPagedResponseAsync<T>(
        this IQueryable<T> source, IPagedQuery pagination, CancellationToken cancellationToken = default)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(pagination);
        cancellationToken.ThrowIfCancellationRequested();

        int size = pagination.PageSize is > 0 and int requested ? Math.Min(requested, 100) : 20;
        int number = Math.Max(1, pagination.PageNumber.GetValueOrDefault());
        long count = await source.LongCountAsync(cancellationToken).ConfigureAwait(false);
        // Avoid rounding a long via double and avoid overflow at long.MaxValue.
        int pages = count == 0 ? 0 : (int)Math.Min(1 + ((count - 1) / size), int.MaxValue);
        int page = Math.Min(number, Math.Max(1, pages));
        long offset = Offset(page, size);
        IReadOnlyCollection<T> items = count == 0 || offset > int.MaxValue
            ? []
            : await source.Skip((int)offset).Take(size).ToListAsync(cancellationToken).ConfigureAwait(false);

        return new PagedResponse<T>
        {
            Items = items,
            PageNumber = page,
            PageSize = size,
            TotalCount = count,
            TotalPages = pages
        };
    }

    private static long Offset(int pageNumber, int pageSize)
        => pageNumber <= 1 || pageSize <= 0 ? 0 : (long)(pageNumber - 1) * pageSize;
}
