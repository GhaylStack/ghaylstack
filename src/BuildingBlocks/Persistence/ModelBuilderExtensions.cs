using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace GhaylStack.Framework.Persistence;

internal static class ModelBuilderExtensions
{
    public static ModelBuilder AppendGlobalQueryFilter<TInterface>(
        this ModelBuilder modelBuilder, string filterName, Expression<Func<TInterface, bool>> filter)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ArgumentException.ThrowIfNullOrWhiteSpace(filterName);
        ArgumentNullException.ThrowIfNull(filter);

        foreach (var entity in modelBuilder.Model.GetEntityTypes().ToArray())
        {
            if (entity.BaseType is not null || entity.IsOwned() || !typeof(TInterface).IsAssignableFrom(entity.ClrType))
            {
                continue;
            }

            var row = Expression.Parameter(entity.ClrType, "row");
            var body = ReplacingExpressionVisitor.Replace(filter.Parameters[0], row, filter.Body);
            var mapping = entity.HasSharedClrType
                ? modelBuilder.SharedTypeEntity(entity.Name, entity.ClrType)
                : modelBuilder.Entity(entity.ClrType);
            mapping.HasQueryFilter(filterName, Expression.Lambda(body, row));
        }

        return modelBuilder;
    }
}
