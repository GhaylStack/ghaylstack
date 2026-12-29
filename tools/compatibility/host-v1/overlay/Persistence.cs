// Historical assembly adapter for an isolated migration build. Excluded from product packaging.
#nullable enable
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Data.Common;

namespace GhaylStack.Framework.Persistence
{
    public static partial class OptionsBuilderExtensions
    {
        public static DbContextOptionsBuilder ConfigureHeroDatabase(this DbContextOptionsBuilder builder, string dbProvider, string connectionString, string migrationsAssembly, bool isDevelopment) =>
            builder.ConfigureGhaylDatabase(dbProvider, connectionString, migrationsAssembly, isDevelopment);

        public static DbContextOptionsBuilder ConfigureHeroDatabase(this DbContextOptionsBuilder builder, string dbProvider, DbConnection connection, string migrationsAssembly, bool isDevelopment) =>
            builder.ConfigureGhaylDatabase(dbProvider, connection, migrationsAssembly, isDevelopment);
    }
}

namespace GhaylStack.Framework.Persistence
{
    public static partial class PersistenceExtensions
    {
        public static IServiceCollection AddHeroDatabaseOptions(this IServiceCollection services, IConfiguration configuration) =>
            services.AddGhaylDatabaseOptions(configuration);

        public static IServiceCollection AddHeroDbContext<TContext>(this IServiceCollection services) where TContext : DbContext =>
            services.AddGhaylDbContext<TContext>();
    }
}
