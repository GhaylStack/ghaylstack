using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Framework.Persistence;

internal static class SpecificationEvaluator
{
    public static IQueryable<T> GetQuery<T>(IQueryable<T> inputQuery, ISpecification<T> specification)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(inputQuery);
        ArgumentNullException.ThrowIfNull(specification);

        var query = specification.AsNoTracking ? inputQuery.AsNoTracking() : inputQuery.AsTracking();
        if (specification.AsSplitQuery)
        {
            query = query.AsSplitQuery();
        }

        if (specification.IgnoreQueryFilters)
        {
            query = query.IgnoreQueryFilters();
        }

        if (specification.Criteria is { } predicate)
        {
            query = query.Where(predicate);
        }

        foreach (var navigation in specification.Includes)
        {
            query = query.Include(navigation);
        }

        foreach (var path in specification.IncludeStrings)
        {
            query = query.Include(path);
        }

        IOrderedQueryable<T>? ordered = null;
        foreach (var (key, descending) in specification.OrderExpressions)
        {
            ordered = (ordered, descending) switch
            {
                (null, true) => query.OrderByDescending(key),
                (null, false) => query.OrderBy(key),
                (_, true) => ordered.ThenByDescending(key),
                (_, false) => ordered.ThenBy(key)
            };
        }

        return ordered ?? query;
    }

    public static IQueryable<TResult> GetQuery<T, TResult>(IQueryable<T> inputQuery, ISpecification<T, TResult> specification)
        where T : class
    {
        var query = GetQuery<T>(inputQuery, specification);
        return query.Select(specification.Selector);
    }
}
