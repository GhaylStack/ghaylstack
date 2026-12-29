using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PolicyOptions = Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions;

namespace GhaylStack.Framework.Web.Cors;

public static partial class Extensions
{
    private const string PolicyName = "GhaylCorsPolicy";

    public static IServiceCollection AddGhaylCors(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.AddTransient<IOptionsFactory<CorsOptions>, CorsOptionsFactory>();
        services.AddOptions<CorsOptions>()
            .Bind(configuration.GetSection(nameof(CorsOptions)))
            .Validate(static options => options.AllowAll || (Present(options.AllowedOrigins) && !options.AllowedOrigins.Contains("*")),
                "CorsOptions: AllowedOrigins are required when AllowAll is false.")
            .Validate(static options => options.AllowAll || Present(options.AllowedHeaders),
                "CorsOptions: AllowedHeaders are required when AllowAll is false.")
            .Validate(static options => options.AllowAll || Present(options.AllowedMethods),
                "CorsOptions: AllowedMethods are required when AllowAll is false.")
            .ValidateOnStart();

        services.AddCors();
        services.AddOptions<PolicyOptions>().Configure<IOptions<CorsOptions>>(static (policies, settings) =>
        {
            var options = settings.Value;
            policies.AddPolicy(PolicyName, policy =>
            {
                policy.AllowCredentials().WithExposedHeaders("ETag");
                if (options.AllowAll)
                {
                    policy.SetIsOriginAllowed(static _ => true).AllowAnyHeader().AllowAnyMethod();
                    return;
                }

                policy.WithOrigins(options.AllowedOrigins)
                    .WithHeaders(options.AllowedHeaders)
                    .WithMethods(options.AllowedMethods);
            });
        });

        return services;
    }

    public static void UseGhaylCors(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.UseCors(PolicyName);
    }

    private static bool Present(string[]? values) =>
        values is { Length: > 0 } && Array.TrueForAll(values, static value => !string.IsNullOrWhiteSpace(value));

    // Configuration binding appends to initialized arrays. Start empty so a restricted policy
    // cannot inherit wildcard headers or methods from the options type.
    private sealed class CorsOptionsFactory(
        IEnumerable<IConfigureOptions<CorsOptions>> setup,
        IEnumerable<IPostConfigureOptions<CorsOptions>> postConfigure,
        IEnumerable<IValidateOptions<CorsOptions>> validators)
        : OptionsFactory<CorsOptions>(setup, postConfigure, validators)
    {
        protected override CorsOptions CreateInstance(string name) => new()
        {
            AllowAll = false,
            AllowedOrigins = [],
            AllowedHeaders = [],
            AllowedMethods = []
        };
    }
}
