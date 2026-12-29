using Asp.Versioning;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Organizations.Contracts;
using GhaylStack.Modules.Workflows.Contracts;
using GhaylStack.Modules.Workflows.Data;
using GhaylStack.Modules.Workflows.Features;
using GhaylStack.Modules.Workflows.Features.v1.SaveWorkflowVersion;
using GhaylStack.Modules.Workflows.Features.v1.ActivateWorkflowVersion;
using GhaylStack.Modules.Workflows.Features.v1.CreateWorkflowRequest;
using GhaylStack.Modules.Workflows.Features.v1.ActOnWorkflow;
using GhaylStack.Modules.Workflows.Features.v1.GrantWorkflowDelegation;
using GhaylStack.Modules.Workflows.Features.v1.RevokeWorkflowDelegation;
using GhaylStack.Modules.Workflows.Features.v1.AttachWorkflowFile;
using GhaylStack.Modules.Workflows.Features.v1.ListWorkflowDefinitions;
using GhaylStack.Modules.Workflows.Features.v1.ListMyWorkflowRequests;
using GhaylStack.Modules.Workflows.Features.v1.ListWorkflowUnits;
using GhaylStack.Modules.Workflows.Features.v1.ListWorkflowTasks;
using GhaylStack.Modules.Workflows.Features.v1.GetWorkflowRequest;
using GhaylStack.Modules.Workflows.Features.v1.ListWorkflowDelegations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

[assembly: GhaylModule(typeof(GhaylStack.Modules.Workflows.WorkflowsModule), 910)]

namespace GhaylStack.Modules.Workflows;

public sealed class WorkflowsModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        PermissionConstants.Register(WorkflowPermissions.All);
        builder.Services.AddSingleton<IOrganizationScopePermissions, WorkflowScopePermissions>();
        builder.Services.AddScoped<IFileAccessPolicy, WorkflowFilePolicy>();
        builder.Services.AddGhaylDbContext<WorkflowsDbContext>();
        builder.Services.AddScoped<IDbInitializer, WorkflowsDbInitializer>();
        builder.Services.AddScoped<WorkflowAccess>();
        builder.Services.AddScoped<WorkflowWriter>();
        builder.Services.AddHealthChecks().AddDbContextCheck<WorkflowsDbContext>("db:workflows");
    }

    public void ConfigureMiddleware(IApplicationBuilder app) { }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var versions = endpoints.NewApiVersionSet().HasApiVersion(new ApiVersion(1)).ReportApiVersions().Build();
        var group = endpoints.MapGroup("api/v{version:apiVersion}/workflows")
            .WithTags("Workflows").WithApiVersionSet(versions).RequireAuthorization();
        group.MapCreateWorkflowVersionEndpoint();
        group.MapSetActiveWorkflowVersionEndpoint();
        group.MapCreateWorkflowRequestEndpoint();
        group.MapSetWorkflowDecisionEndpoint();
        group.MapCreateWorkflowDelegationEndpoint();
        group.MapDeleteWorkflowDelegationEndpoint();
        group.MapAddWorkflowFileEndpoint();
        group.MapListWorkflowDefinitionsEndpoint();
        group.MapListMyWorkflowRequestsEndpoint();
        group.MapListWorkflowTasksEndpoint();
        group.MapListWorkflowUnitsEndpoint();
        group.MapGetWorkflowRequestEndpoint();
        group.MapListWorkflowDelegationsEndpoint();
    }
}

internal sealed class WorkflowScopePermissions : IOrganizationScopePermissions
{
    public IReadOnlyCollection<string> Permissions { get; } = WorkflowPermissions.All.Select(p => p.Name).ToArray();
}
