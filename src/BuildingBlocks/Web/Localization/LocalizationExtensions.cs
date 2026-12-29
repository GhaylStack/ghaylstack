using System.Globalization;
using GhaylStack.Framework.Core.Localization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Web.Localization;

public static class LocalizationExtensions
{
    public static IServiceCollection AddGhaylLocalization(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        if (!services.Any(entry => entry.ImplementationInstance is UiCultureConfiguration))
        {
            services.AddLocalization(options => options.ResourcesPath = string.Empty);
            services.AddSingleton<IConfigureOptions<RequestLocalizationOptions>>(
                new UiCultureConfiguration(configuration["LocalizationOptions:DefaultCulture"]));
        }

        return services;
    }

    public static IApplicationBuilder UseGhaylLocalization(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.Properties.TryAdd(typeof(LocalizationExtensions).FullName!, true))
        {
            app.UseRequestLocalization();
        }

        return app;
    }

    private sealed class UiCultureConfiguration(string? preferred) : IConfigureOptions<RequestLocalizationOptions>
    {
        public void Configure(RequestLocalizationOptions options)
        {
            var uiCultures = SupportedCultures.Tags.Select(tag => CultureInfo.GetCultureInfo(tag)).ToList();
            var fallback = uiCultures.Find(culture => culture.Name == preferred)
                           ?? CultureInfo.GetCultureInfo(SupportedCultures.Default);
            options.DefaultRequestCulture = new RequestCulture(CultureInfo.InvariantCulture, fallback);
            options.SupportedCultures = [CultureInfo.InvariantCulture];
            options.SupportedUICultures = uiCultures;
            options.ApplyCurrentCultureToResponseHeaders = true;
            options.RequestCultureProviders =
            [
                new QueryStringRequestCultureProvider(),
                new UserLocaleRequestCultureProvider(),
                new AcceptLanguageHeaderRequestCultureProvider()
            ];
        }
    }
}
