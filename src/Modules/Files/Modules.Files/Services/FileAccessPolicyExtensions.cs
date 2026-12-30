using GhaylStack.Modules.Files.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GhaylStack.Modules.Files.Services;

public static class FileAccessPolicyExtensions
{
    public static IServiceCollection AddFileAccessPolicy<TPolicy>(this IServiceCollection services)
        where TPolicy : class, IFileAccessPolicy
    {
        ArgumentNullException.ThrowIfNull(services);
        return services.AddScoped<IFileAccessPolicy, TPolicy>();
    }
}
