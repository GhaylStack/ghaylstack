using System.Linq.Expressions;

namespace GhaylStack.Framework.Persistence;

public interface ISpecification<T, TResult> : ISpecification<T> where T : class
{
    Expression<Func<T, TResult>> Selector { get; }
}
