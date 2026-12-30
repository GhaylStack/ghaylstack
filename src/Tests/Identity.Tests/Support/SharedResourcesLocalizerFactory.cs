using GhaylStack.Framework.Core.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Identity.Tests.Support;

internal static class SharedResourcesLocalizerFactory
{
    public static IStringLocalizer<SharedResources> Create()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization(settings => settings.ResourcesPath = string.Empty);

        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IStringLocalizer<SharedResources>>();
    }
}
