using Finbuckle.MultiTenant.AspNetCore.Extensions;
using Microsoft.AspNetCore.Builder;

namespace GhaylStack.Modules.Multitenancy;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1724:Type names should not match namespaces",
    Justification = "The existing Extensions type is a public entry point in deployed hosts.")]
public static class Extensions
{
    public static WebApplication UseGhaylMultiTenantDatabases(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseMultiTenant();
        return app;
    }

    public static WebApplication UseHeroMultiTenantDatabases(this WebApplication app)
        => app.UseGhaylMultiTenantDatabases();
}
