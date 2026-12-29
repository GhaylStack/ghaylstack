using System.Linq.Expressions;

namespace GhaylStack.Framework.Persistence;

public sealed record OrderExpression<T>(Expression<Func<T, object>> KeySelector, bool Descending)
    where T : class;
