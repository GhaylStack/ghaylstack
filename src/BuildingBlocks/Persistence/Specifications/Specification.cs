using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Query;

namespace GhaylStack.Framework.Persistence.Specifications;

public abstract class Specification<T> : ISpecification<T> where T : class
{
    private readonly List<Expression<Func<T, object>>> _includes = [];
    private readonly List<string> _paths = [];
    private readonly List<OrderExpression<T>> _ordering = [];

    public Expression<Func<T, bool>>? Criteria { get; private set; }
    public IReadOnlyList<Expression<Func<T, object>>> Includes => _includes;
    public IReadOnlyList<string> IncludeStrings => _paths;
    public IReadOnlyList<OrderExpression<T>> OrderExpressions => _ordering;
    public bool AsNoTracking { get; private set; } = true;
    public bool AsSplitQuery { get; }
    public bool IgnoreQueryFilters { get; }

    protected void Where(Expression<Func<T, bool>> expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        if (Criteria is null)
        {
            Criteria = expression;
            return;
        }

        var argument = Criteria.Parameters[0];
        var next = ReplacingExpressionVisitor.Replace(expression.Parameters[0], argument, expression.Body);
        Criteria = Expression.Lambda<Func<T, bool>>(Expression.AndAlso(Criteria.Body, next), argument);
    }

    protected void Include(Expression<Func<T, object>> includeExpression)
    {
        ArgumentNullException.ThrowIfNull(includeExpression);
        _includes.Add(includeExpression);
    }

    protected void Include(string includeString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(includeString);
        _paths.Add(includeString);
    }

    protected void OrderBy(Expression<Func<T, object>> keySelector) => AppendKey(keySelector, descending: false);

    protected void OrderByDescending(Expression<Func<T, object>> keySelector) => AppendKey(keySelector, descending: true);

    protected void ThenBy(Expression<Func<T, object>> keySelector) => AppendKey(keySelector, descending: false);

    protected void ThenByDescending(Expression<Func<T, object>> keySelector) => AppendKey(keySelector, descending: true);

    protected void ClearOrderExpressions() => _ordering.Clear();

    protected void AsNoTrackingQuery() => AsNoTracking = true;

    protected void ApplySortingOverride(
        string? sortExpression,
        Action applyDefaultOrdering,
        IReadOnlyDictionary<string, Expression<Func<T, object>>> sortMappings)
    {
        ArgumentNullException.ThrowIfNull(applyDefaultOrdering);
        ArgumentNullException.ThrowIfNull(sortMappings);
        ClearOrderExpressions();

        if (!string.IsNullOrWhiteSpace(sortExpression))
        {
            foreach (var token in sortExpression.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var field = token[0] is '+' or '-' ? token[1..].Trim() : token;
                if (field.Length > 0 && sortMappings.TryGetValue(field, out var key))
                {
                    AppendKey(key, token[0] == '-');
                }
            }
        }

        if (_ordering.Count == 0)
        {
            applyDefaultOrdering();
        }
    }

    private void AppendKey(Expression<Func<T, object>> keySelector, bool descending)
    {
        ArgumentNullException.ThrowIfNull(keySelector);
        _ordering.Add(new OrderExpression<T>(keySelector, descending));
    }
}
