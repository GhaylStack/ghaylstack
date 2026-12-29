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
using GhaylStack.Modules.Webhooks.Features.v1.TestWebhookSubscription;
using GhaylStack.Modules.Webhooks.Features.v1.GetWebhookSubscriptions;
using GhaylStack.Modules.Webhooks.Features.v1.GetWebhookDeliveries;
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
        services.AddSingleton<IWebhookSecretProtector, WebhookSecretProtector>();
        services.AddScoped<IWebhookDeliveryService, WebhookDeliveryService>();
        services.AddScoped<IWebhookDispatcher, WebhookDispatcher>();
        services.AddScoped<WebhookDispatchJob>();
        services.AddScoped(typeof(IIntegrationEventHandler<>), typeof(WebhookFanoutHandler<>));

        services.AddHttpClient(WebhookDeliveryService.ClientName)
            .RemoveAllLoggers()
            .ConfigurePrimaryHttpMessageHandler(static () => new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseProxy = false,
                ConnectCallback = WebhookUrlGuard.ConnectAsync
            })
            .AddGhaylResilience(builder.Configuration);

        services.AddHealthChecks().AddDbContextCheck<WebhookDbContext>(
            "db:webhooks", failureStatus: HealthStatus.Unhealthy);
    }

    public void ConfigureMiddleware(IApplicationBuilder app)
    {
        // Authentication and tenant resolution belong to the host pipeline.
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var version = new ApiVersion(1, 0);
        var supported = endpoints.NewApiVersionSet().HasApiVersion(version).ReportApiVersions().Build();
        var group = endpoints.MapGroup("api/v{version:apiVersion}/webhooks")
            .WithApiVersionSet(supported)
            .MapToApiVersion(version)
            .WithTags("Webhooks")
            .RequireAuthorization();

        group.MapCreateWebhookSubscriptionEndpoint();
        group.MapDeleteWebhookSubscriptionEndpoint();
        group.MapTestWebhookSubscriptionEndpoint();
        group.MapGetWebhookSubscriptionsEndpoint();
        group.MapGetWebhookDeliveriesEndpoint();
    }
}
