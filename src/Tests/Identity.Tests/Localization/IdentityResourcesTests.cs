using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Shouldly;
using Xunit;

namespace Identity.Tests.Localization;

public sealed class IdentityResourcesTests
{
    [Fact]
    public void Every_ptBR_key_exists_in_the_neutral_catalog()
    {
        var neutral = KeysFor(string.Empty);
        var brazilian = KeysFor("pt-BR");

        neutral.ShouldNotBeEmpty();
        var ordinal = StringComparer.Ordinal;
        brazilian.Except(neutral, ordinal).Order(ordinal).ShouldBeEmpty();
    }

    [Fact]
    public void Known_key_resolves_and_differs_between_en_and_pt()
    {
        const string key = "Identity.UserNotFound";
        var catalog = BuildLocalizer();
        var saved = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo("en-US");
            var english = catalog[key];
            english.ResourceNotFound.ShouldBeFalse($"Missing English resource {key}");
            english.Value.ShouldBe("User not found.");

            CultureInfo.CurrentUICulture = new CultureInfo("pt-BR");
            var portuguese = catalog[key];
            portuguese.ResourceNotFound.ShouldBeFalse($"Missing Brazilian Portuguese resource {key}");
            portuguese.Value.ShouldBe("Usuário não encontrado.");
            portuguese.Value.ShouldNotBe(english.Value);
        }
        finally
        {
            CultureInfo.CurrentUICulture = saved;
        }
    }

    private static IStringLocalizer BuildLocalizer()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddLocalization(options => options.ResourcesPath = string.Empty);

        using var provider = services.BuildServiceProvider();
        var factory = provider.GetRequiredService<IStringLocalizerFactory>();
        return factory.Create(typeof(IdentityResources));
    }

    private static List<string> KeysFor(string culture)
    {
        var catalog = BuildLocalizer();
        var saved = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = culture.Length == 0
                ? CultureInfo.InvariantCulture
                : new CultureInfo(culture);
            return catalog.GetAllStrings(includeParentCultures: false)
                .Select(resource => resource.Name)
                .ToList();
        }
        finally
        {
            CultureInfo.CurrentUICulture = saved;
        }
    }
}
