using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Web.Realtime;

/// <summary>Transition surface for hosts still participating in the original pub/sub namespace.</summary>
public static class HeroRealtimeExtensions
{
    public static IServiceCollection AddHeroRealtime(this IServiceCollection services, IConfiguration configuration) =>
        GhaylRealtimeExtensions.Register(services, configuration, "fsh-signalr");

    public static IEndpointRouteBuilder MapHeroRealtime(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapGhaylRealtime();
}
