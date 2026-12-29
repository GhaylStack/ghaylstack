// Historical assembly adapter for an isolated migration build. Excluded from product packaging.
#nullable enable
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Quota
{
    public static partial class Extensions
    {
        public static IServiceCollection AddHeroQuotas(this IServiceCollection services, IConfiguration configuration) =>
            services.AddGhaylQuotas(configuration);

        public static IApplicationBuilder UseHeroQuotas(this IApplicationBuilder app) =>
            app.UseGhaylQuotas();
    }
}
