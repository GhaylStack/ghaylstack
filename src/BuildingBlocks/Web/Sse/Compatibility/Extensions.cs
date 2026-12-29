using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Web.Sse;

[SuppressMessage("Naming", "CA1724", Justification = "Keeps the released static extension type for existing binaries.")]
public static class Extensions
{
    public static IServiceCollection AddHeroSse(this IServiceCollection services) => services.AddGhaylSse();
}

public static class SseEndpoints
{
    public static IEndpointRouteBuilder MapHeroSseEndpoints(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGhaylSseEndpoints();
}
