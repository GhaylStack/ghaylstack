using Finbuckle.MultiTenant.EntityFrameworkCore.Extensions;
using GhaylStack.Framework.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Framework.Persistence;

public static class TenantIsolationExtensions
{
    public static void ApplyTenantIsolationByDefault(this ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);

        foreach (var entity in modelBuilder.Model.GetEntityTypes().ToArray())
        {
            if (entity.IsOwned() || entity.ClrType is null || entity.FindPrimaryKey() is null ||
                typeof(IGlobalEntity).IsAssignableFrom(entity.ClrType) || entity.IsMultiTenant())
            {
                continue;
            }

            // An implicit join table can share its CLR type with several other
            // tables. Resolve its existing EF name instead of inventing a new type.
            var mapping = entity.HasSharedClrType
                ? modelBuilder.SharedTypeEntity(entity.Name, entity.ClrType)
                : modelBuilder.Entity(entity.ClrType);
            mapping.IsMultiTenant().AdjustUniqueIndexes();
        }
    }
}
