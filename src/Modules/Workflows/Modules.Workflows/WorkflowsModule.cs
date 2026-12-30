using Asp.Versioning;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Organizations.Contracts;
using GhaylStack.Modules.Workflows.Contracts;
using GhaylStack.Modules.Workflows.Data;
using GhaylStack.Modules.Workflows.Features;
using GhaylStack.Modules.Workflows.Features.v1.ActOnWorkflow;
using GhaylStack.Modules.Workflows.Features.v1.ActivateWorkflowVersion;
using GhaylStack.Modules.Workflows.Features.v1.AttachWorkflowFile;
using GhaylStack.Modules.Workflows.Features.v1.CreateWorkflowRequest;
using GhaylStack.Modules.Workflows.Features.v1.GetWorkflowRequest;
using GhaylStack.Modules.Workflows.Features.v1.GrantWorkflowDelegation;
using GhaylStack.Modules.Workflows.Features.v1.ListMyWorkflowRequests;
using GhaylStack.Modules.Workflows.Features.v1.ListWorkflowDefinitions;
using GhaylStack.Modules.Workflows.Features.v1.ListWorkflowDelegations;
using GhaylStack.Modules.Workflows.Features.v1.ListWorkflowTasks;
using GhaylStack.Modules.Workflows.Features.v1.ListWorkflowUnits;
using GhaylStack.Modules.Workflows.Features.v1.RevokeWorkflowDelegation;
using GhaylStack.Modules.Workflows.Features.v1.SaveWorkflowVersion;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

[assembly: GhaylModule(typeof(GhaylStack.Modules.Workflows.WorkflowsModule), order: 910)]

namespace GhaylStack.Modules.Workflows;

public sealed class WorkflowsModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        PermissionConstants.Register(WorkflowPermissions.All);

        var services = builder.Services;
        services.AddSingleton<IOrganizationScopePermissions>(static _ => new WorkflowScopePermissions());
        services.AddScoped<IFileAccessPolicy, WorkflowFilePolicy>();
        services.AddGhaylDbContext<WorkflowsDbContext>();
        services.AddScoped<IDbInitializer, WorkflowsDbInitializer>();
        services.AddScoped<WorkflowAccess>();
        services.AddScoped<WorkflowWriter>();
        services.AddHealthChecks().AddDbContextCheck<WorkflowsDbContext>("db:workflows");
    }

    public void ConfigureMiddleware(IApplicationBuilder app)
    {
        // Workflow authorization is handled by the endpoints and command handlers.
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var versions = endpoints.NewApiVersionSet()
            .HasApiVersion(new ApiVersion(majorVersion: 1))
            .ReportApiVersions()
            .Build();

        var workflows = endpoints.MapGroup("api/v{version:apiVersion}/workflows")
            .WithApiVersionSet(versions)
            .WithTags("Workflows")
            .RequireAuthorization();

        workflows.MapCreateWorkflowVersionEndpoint();
        workflows.MapSetActiveWorkflowVersionEndpoint();
        workflows.MapCreateWorkflowRequestEndpoint();
        // The command distinguishes owners, approvers and eligible delegates.
        workflows.MapSetWorkflowDecisionEndpoint();
        workflows.MapCreateWorkflowDelegationEndpoint();
        workflows.MapDeleteWorkflowDelegationEndpoint();
        workflows.MapAddWorkflowFileEndpoint();

        workflows.MapListWorkflowDefinitionsEndpoint();
        workflows.MapListMyWorkflowRequestsEndpoint();
        workflows.MapListWorkflowTasksEndpoint();
        workflows.MapListWorkflowUnitsEndpoint();
        workflows.MapGetWorkflowRequestEndpoint();
        workflows.MapListWorkflowDelegationsEndpoint();
    }
}

internal sealed class WorkflowScopePermissions : IOrganizationScopePermissions
{
    public IReadOnlyCollection<string> Permissions { get; } =
        WorkflowPermissions.All.Select(static permission => permission.Name).ToList().AsReadOnly();
}
