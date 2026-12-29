// Historical assembly adapter for an isolated migration build. Excluded from product packaging.
#nullable enable
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Caching
{
    public static partial class Extensions
    {
        public static IServiceCollection AddHeroCaching(this IServiceCollection services, IConfiguration configuration) =>
            services.AddGhaylCaching(configuration);
    }
}
