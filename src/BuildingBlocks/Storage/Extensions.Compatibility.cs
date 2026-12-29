using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Framework.Storage;

// Retain existing extension call sites while new consumers use the neutral registration names.
public static partial class Extensions
{
    public static IServiceCollection AddHeroLocalFileStorage(this IServiceCollection services) =>
        AddGhaylLocalFileStorage(services);

    public static IServiceCollection AddHeroStorage(this IServiceCollection services, IConfiguration configuration) =>
        AddGhaylStorage(services, configuration);
}
