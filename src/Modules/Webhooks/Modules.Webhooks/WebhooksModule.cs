using Asp.Versioning;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.HttpResilience;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Webhooks;
using GhaylStack.Modules.Webhooks.Contracts.Authorization;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Features.v1.CreateWebhookSubscription;
using GhaylStack.Modules.Webhooks.Features.v1.DeleteWebhookSubscription;
using GhaylStack.Modules.Webhooks.Features.v1.GetWebhookDeliveries;
using GhaylStack.Modules.Webhooks.Features.v1.GetWebhookSubscriptions;
using GhaylStack.Modules.Webhooks.Features.v1.TestWebhookSubscription;
using GhaylStack.Modules.Webhooks.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

[assembly: GhaylModule(typeof(WebhooksModule), order: 400)]

namespace GhaylStack.Modules.Webhooks;

public sealed class WebhooksModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        PermissionConstants.Register(WebhooksPermissions.All);

        var services = builder.Services;
        services.AddGhaylDbContext<WebhookDbContext>();
        services.AddScoped<IDbInitializer, WebhookDbInitializer>();
        services.AddHealthChecks().AddDbContextCheck<WebhookDbContext>("db:webhooks", HealthStatus.Unhealthy);

        services.AddSingleton<IWebhookSecretProtector, WebhookSecretProtector>();
        services.AddScoped<IWebhookDeliveryService, WebhookDeliveryService>();
        services.AddScoped<IWebhookDispatcher, WebhookDispatcher>();
        services.AddScoped<WebhookDispatchJob>();
        services.AddScoped(typeof(IIntegrationEventHandler<>), typeof(WebhookFanoutHandler<>));

        services.AddHttpClient(WebhookDeliveryService.ClientName)
            .RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(CreateTransport)
            .AddGhaylResilience(builder.Configuration);
    }

    public void ConfigureMiddleware(IApplicationBuilder app)
    {
        // The shared pipeline authenticates callers and selects their tenant.
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var version = new ApiVersion(1);
        var versions = endpoints.NewApiVersionSet().HasApiVersion(version).ReportApiVersions().Build();
        var webhooks = endpoints.MapGroup("api/v{version:apiVersion}/webhooks")
            .WithTags("Webhooks")
            .WithApiVersionSet(versions)
            .MapToApiVersion(version)
            .RequireAuthorization();

        webhooks.MapCreateWebhookSubscriptionEndpoint();
        webhooks.MapDeleteWebhookSubscriptionEndpoint();
        webhooks.MapTestWebhookSubscriptionEndpoint();
        webhooks.MapGetWebhookSubscriptionsEndpoint();
        webhooks.MapGetWebhookDeliveriesEndpoint();
    }

    private static SocketsHttpHandler CreateTransport() => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectCallback = WebhookUrlGuard.ConnectAsync,
    };
}
