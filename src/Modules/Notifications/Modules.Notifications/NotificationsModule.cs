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
        services.AddGhaylDbContext<NotificationsDbContext>();
        services.AddScoped<IDbInitializer, NotificationsDbInitializer>();
        services.AddHealthChecks()
            .AddDbContextCheck<NotificationsDbContext>("db:notifications", HealthStatus.Unhealthy);

        var assembly = typeof(NotificationsModule).Assembly;
        services.AddValidatorsFromAssembly(assembly);
        services.AddIntegrationEventHandlers(assembly);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var inboxVersion = new ApiVersion(1, 0);
        var versions = endpoints.NewApiVersionSet()
            .HasApiVersion(inboxVersion)
            .ReportApiVersions()
            .Build();

        var inbox = endpoints.MapGroup("api/v{version:apiVersion}/notifications")
            .WithApiVersionSet(versions)
            .MapToApiVersion(inboxVersion)
            .WithTags("Notifications")
            .RequireAuthorization();

        inbox.MapListNotificationsEndpoint();
        inbox.MapGetUnreadCountEndpoint();
        inbox.MapMarkAllNotificationsReadEndpoint();
        inbox.MapMarkNotificationReadEndpoint();
    }
}
