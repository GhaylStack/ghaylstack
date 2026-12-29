// Historical assembly adapter for an isolated migration build. Excluded from product packaging.
#nullable enable
using Microsoft.AspNetCore.Builder;

namespace GhaylStack.Modules.Multitenancy
{
    public static partial class Extensions
    {
        public static WebApplication UseHeroMultiTenantDatabases(this WebApplication app) =>
            app.UseGhaylMultiTenantDatabases();
    }
}
