// Historical assembly adapter for an isolated migration build. Excluded from product packaging.
#nullable enable
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Storage
{
    public static partial class Extensions
    {
        public static IServiceCollection AddHeroLocalFileStorage(this IServiceCollection services) =>
            services.AddGhaylLocalFileStorage();

        public static IServiceCollection AddHeroStorage(this IServiceCollection services, IConfiguration configuration) =>
            services.AddGhaylStorage(configuration);
    }
}
