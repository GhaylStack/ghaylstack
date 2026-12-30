using GhaylStack.Framework.Core.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Framework.Tests.Localization;

internal static class SharedResourcesLocalizerFactory
{
    public static IStringLocalizer<SharedResources> Create() =>
        BuildProvider().GetRequiredService<IStringLocalizer<SharedResources>>();

    public static IStringLocalizerFactory CreateFactory() =>
        BuildProvider().GetRequiredService<IStringLocalizerFactory>();

    private static ServiceProvider BuildProvider()
    {
        var registrations = new ServiceCollection();
        registrations.AddLogging();
        // The resource files are embedded alongside their marker types.
        registrations.AddLocalization(settings => settings.ResourcesPath = string.Empty);
        return registrations.BuildServiceProvider();
    }
}
