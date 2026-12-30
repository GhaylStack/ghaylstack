using Asp.Versioning;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Organizations.Contracts;
using GhaylStack.Modules.Reporting.Contracts;
using GhaylStack.Modules.Tickets;
using GhaylStack.Modules.Tickets.Contracts.Authorization;
using GhaylStack.Modules.Tickets.Data;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.AddTicketComment;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.AssignTicket;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.CloseTicket;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.CreateTicket;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.DeleteTicket;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.GetSlaHistory;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.GetSlaMetrics;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.GetTicketById;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.ListSlaPolicies;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.ListSlaUnits;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.ListTicketComments;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.ListTrashedTickets;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.ReopenTicket;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.ResolveTicket;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.RestoreTicket;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.SaveSlaPolicy;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.SearchTickets;
using GhaylStack.Modules.Tickets.Features.v1.Tickets.UpdateTicket;
using GhaylStack.Modules.Tickets.Reporting;
using GhaylStack.Modules.Tickets.Sla;
using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

[assembly: GhaylModule(typeof(TicketsModule), order: 700)]

namespace GhaylStack.Modules.Tickets;

public sealed class TicketsModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        PermissionConstants.Register(TicketsPermissions.All);

        var services = builder.Services;
        services.AddScoped<IReportDataProvider, TicketReportProvider>();
        services.AddScoped<IFileAccessPolicy, TicketFileAccessPolicy>();
        services.AddSingleton<IOrganizationScopePermissions, TicketScopePermissions>();

        services.AddOptions<TicketSlaOptions>()
            .Bind(builder.Configuration.GetSection("Tickets:Sla"))
            .Validate(static sla => sla.BatchSize is >= 1 and <= 500,
                "Tickets:Sla:BatchSize must be between 1 and 500.")
            .Validate(static sla => sla.RetryMinutes is >= 1 and <= 1440,
                "Tickets:Sla:RetryMinutes must be between 1 and 1440.")
            .ValidateOnStart();
        services.AddScoped<TicketServiceLevels>();
        services.AddScoped<TicketSlaScanner>();
        services.AddScoped<TicketSlaJob>();

        services.AddGhaylDbContext<TicketsDbContext>();
        services.AddScoped<IDbInitializer, TicketsDbInitializer>();
        services.AddHealthChecks()
            .AddDbContextCheck<TicketsDbContext>("db:tickets", HealthStatus.Unhealthy);
    }

    public void ConfigureMiddleware(IApplicationBuilder app)
    {
        // Tickets uses the host middleware pipeline.
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var versions = endpoints.NewApiVersionSet()
            .HasApiVersion(new ApiVersion(1))
            .ReportApiVersions()
            .Build();

        // Each ticket helper includes the tickets segment in its own template.
        var api = endpoints.MapGroup("api/v{version:apiVersion}")
            .WithApiVersionSet(versions)
            .WithTags("Tickets")
            .RequireAuthorization();

        api.MapListTrashedTicketsEndpoint();
        api.MapAddTicketCommentEndpoint();
        api.MapListTicketCommentsEndpoint();
        api.MapRestoreTicketEndpoint();
        api.MapAssignTicketEndpoint();
        api.MapResolveTicketEndpoint();
        api.MapReopenTicketEndpoint();
        api.MapCloseTicketEndpoint();

        api.MapCreateSlaPolicyVersionEndpoint();
        api.MapListSlaPoliciesEndpoint();
        api.MapListSlaUnitsEndpoint();
        api.MapGetSlaMetricsEndpoint();
        api.MapGetSlaHistoryEndpoint();

        endpoints.ServiceProvider.GetService<IRecurringJobManager>()?.AddOrUpdate<TicketSlaJob>(
            "tickets-sla-scan",
            job => job.RunAsync(CancellationToken.None),
            Cron.Minutely(),
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });

        api.MapCreateTicketEndpoint();
        api.MapSearchTicketsEndpoint();
        api.MapUpdateTicketEndpoint();
        api.MapDeleteTicketEndpoint();
        api.MapGetTicketByIdEndpoint();
    }
}
