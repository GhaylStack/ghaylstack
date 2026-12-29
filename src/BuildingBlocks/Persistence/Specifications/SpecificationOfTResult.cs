using System.Linq.Expressions;

namespace GhaylStack.Framework.Persistence;

public abstract class Specification<T, TResult> : Specifications.Specification<T>, ISpecification<T, TResult>
    where T : class
{
    private Expression<Func<T, TResult>>? _selector;

    public Expression<Func<T, TResult>> Selector
        => _selector ?? throw new InvalidOperationException("A projection must be configured with Select.");

    protected void Select(Expression<Func<T, TResult>> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        _selector = selector;
    }
}
