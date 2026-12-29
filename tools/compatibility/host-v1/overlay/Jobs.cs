// Historical assembly adapter for an isolated migration build. Excluded from product packaging.
#nullable enable
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Jobs
{
    public static partial class Extensions
    {
        public static IServiceCollection AddHeroJobs(this IServiceCollection services) =>
            services.AddGhaylJobs();

        public static IApplicationBuilder UseHeroJobDashboard(this IApplicationBuilder app, IConfiguration config) =>
            app.UseGhaylJobDashboard(config);
    }
}
