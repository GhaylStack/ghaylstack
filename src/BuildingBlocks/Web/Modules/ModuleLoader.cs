using System.Reflection;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Framework.Web.Modules;

/// <summary>Discovers modules at startup and runs their hooks on the host that registered them.</summary>
public static class ModuleLoader
{
    private sealed record Catalog(IModule[] Modules);

    /// <summary>
    /// Configures this host once. Omitting assemblies discovers loaded modules without scanning validators.
    /// A failed registration is terminal for this builder because module callbacks can change host state.
    /// </summary>
    public static IHostApplicationBuilder AddModules(this IHostApplicationBuilder builder, params Assembly[] assemblies)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(assemblies);
        if (Array.Exists(assemblies, static source => source is null))
        {
            throw new ArgumentException("Module assemblies cannot contain null entries.", nameof(assemblies));
        }

        // Only synchronize publication of the per-builder operation. Run user code outside the dictionary lock.
        Lazy<Catalog> registration;
        var properties = builder.Properties;
        lock (properties)
        {
            if (properties.TryGetValue(typeof(Catalog), out var existing))
            {
                registration = (Lazy<Catalog>)existing;
            }
            else
            {
                registration = new Lazy<Catalog>(() => Configure(builder, assemblies));
                properties.Add(typeof(Catalog), registration);
            }
        }

        _ = registration.Value;
        return builder;
    }

    /// <summary>Installs middleware at the caller's chosen point in the application pipeline.</summary>
    public static IApplicationBuilder UseModuleMiddlewares(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        foreach (var module in GetModules(app.ApplicationServices))
        {
            module.ConfigureMiddleware(app);
        }

        return app;
    }

    /// <summary>Maps the endpoints for this host's configured modules.</summary>
    public static IEndpointRouteBuilder MapModules(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        foreach (var module in GetModules(endpoints.ServiceProvider))
        {
            module.MapEndpoints(endpoints);
        }

        return endpoints;
    }

    private static IModule[] GetModules(IServiceProvider services) => services.GetService<Catalog>()?.Modules ?? [];

    private static Catalog Configure(IHostApplicationBuilder builder, Assembly[] assemblies)
    {
        var explicitSources = assemblies.Length > 0;
        var sources = explicitSources ? assemblies.Distinct().ToArray() : AppDomain.CurrentDomain.GetAssemblies();

        // Choose the first declaration before sorting so a later order hint cannot move the module.
        var modules = sources
            .SelectMany(source => source.GetCustomAttributes<GhaylModuleAttribute>())
            .Where(declaration => typeof(IModule).IsAssignableFrom(declaration.ModuleType))
            .DistinctBy(declaration => declaration.ModuleType)
            .OrderBy(declaration => declaration.Order)
            .ThenBy(declaration => declaration.ModuleType.Name, StringComparer.Ordinal)
            .Select(declaration => (IModule)Activator.CreateInstance(declaration.ModuleType)!)
            .ToArray();

        if (explicitSources)
        {
            builder.Services.AddValidatorsFromAssemblies(sources, ServiceLifetime.Scoped);
        }

        foreach (var module in modules)
        {
            module.ConfigureServices(builder);
        }

        // Never expose a partially configured list to either pipeline phase.
        var catalog = new Catalog(modules);
        builder.Services.AddSingleton(catalog);
        return catalog;
    }
}
