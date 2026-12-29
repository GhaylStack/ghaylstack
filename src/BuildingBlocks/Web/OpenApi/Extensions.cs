using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

namespace GhaylStack.Framework.Web.OpenApi;

public static partial class Extensions
{
    public static IServiceCollection AddGhaylOpenApi(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var section = configuration.GetSection(nameof(OpenApiOptions));
        services.AddOptions<OpenApiOptions>()
            .Bind(section)
            .Validate(static options => !string.IsNullOrWhiteSpace(options.Title), "OpenApi:Title is required.")
            .Validate(static options => !string.IsNullOrWhiteSpace(options.Description), "OpenApi:Description is required.")
            .ValidateOnStart();

        var names = section.GetSection(nameof(OpenApiOptions.Versions)).Get<string[]>() ?? [];
        var documents = new Documents(names.Where(static name => !string.IsNullOrWhiteSpace(name))
            .Select(static name => name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).DefaultIfEmpty("v1").ToArray());
        services.AddSingleton(documents);
        foreach (var version in documents.Names)
        {
            services.AddOpenApi(version, document =>
            {
                document.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
                document.AddDocumentTransformer((api, context, _) =>
                {
                    var options = context.ApplicationServices.GetRequiredService<IOptions<OpenApiOptions>>().Value;
                    api.Info = Describe(options, context.DocumentName);
                    return Task.CompletedTask;
                });
            });
        }

        return services;
    }

    public static void UseGhaylOpenApi(this WebApplication app, string openApiPath = "/openapi/{documentName}.json")
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentException.ThrowIfNullOrWhiteSpace(openApiPath);

        app.MapOpenApi(openApiPath);
        var documents = app.Services.GetRequiredService<Documents>();
        app.MapScalarApiReference(reference =>
        {
            reference.WithTitle(app.Configuration["OpenApi:Title"] ?? "GhaylStack API")
                .WithOpenApiRoutePattern(openApiPath)
                .WithTheme(ScalarTheme.Alternate)
                .EnableDarkMode()
                .HideModels()
                .AddPreferredSecuritySchemes("Bearer");

            foreach (var version in documents.Names)
            {
                reference.AddDocument(version);
            }
        });
    }

    private sealed record Documents(string[] Names);

    private static OpenApiInfo Describe(OpenApiOptions options, string documentName)
    {
        var info = new OpenApiInfo
        {
            Title = options.Title,
            Description = options.Description,
            Version = string.IsNullOrWhiteSpace(options.Version) ? documentName : options.Version
        };
        if (options.Contact is { } contact)
        {
            info.Contact = new OpenApiContact { Name = contact.Name, Email = contact.Email, Url = contact.Url };
        }

        if (options.License is { } license)
        {
            info.License = new OpenApiLicense { Name = license.Name, Url = license.Url };
        }

        return info;
    }
}
