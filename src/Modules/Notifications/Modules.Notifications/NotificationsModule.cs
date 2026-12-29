using Asp.Versioning;
using FluentValidation;
using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Notifications.Contracts.Authorization;
using GhaylStack.Modules.Notifications.Data;
using GhaylStack.Modules.Notifications.Features.v1.GetUnreadCount;
using GhaylStack.Modules.Notifications.Features.v1.ListNotifications;
using GhaylStack.Modules.Notifications.Features.v1.MarkAllNotificationsRead;
using GhaylStack.Modules.Notifications.Features.v1.MarkNotificationRead;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Modules.Notifications;

public sealed class NotificationsModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        PermissionConstants.Register(NotificationPermissions.All);

        var services = builder.Services;
        var module = typeof(NotificationsModule).Assembly;
        services.AddGhaylDbContext<NotificationsDbContext>();
        services.AddScoped<IDbInitializer, NotificationsDbInitializer>();
        services.AddValidatorsFromAssembly(module);
        services.AddIntegrationEventHandlers(module);
        services.AddHealthChecks()
            .AddDbContextCheck<NotificationsDbContext>("db:notifications", HealthStatus.Unhealthy);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var version = new ApiVersion(1, 0);
        var versions = endpoints.NewApiVersionSet()
            .HasApiVersion(version)
            .ReportApiVersions()
            .Build();

        var inbox = endpoints.MapGroup("api/v{version:apiVersion}/notifications")
            .WithApiVersionSet(versions)
            .MapToApiVersion(version)
            .WithTags("Notifications")
            .RequireAuthorization();

        inbox.MapListNotificationsEndpoint();
        inbox.MapGetUnreadCountEndpoint();
        inbox.MapMarkAllNotificationsReadEndpoint();
        inbox.MapMarkNotificationReadEndpoint();
    }
}
