namespace GhaylStack.Framework.Persistence;

public static class SpecificationExtensions
{
    public static IQueryable<T> ApplySpecification<T>(this IQueryable<T> query, ISpecification<T> specification)
        where T : class
        => SpecificationEvaluator.GetQuery(query, specification);

    public static IQueryable<TResult> ApplySpecification<T, TResult>(
        this IQueryable<T> query, ISpecification<T, TResult> specification)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(specification);
        return SpecificationEvaluator.GetQuery<T, TResult>(query, specification);
    }
}
