using GhaylStack.Modules.Reporting.Contracts;
using GhaylStack.Modules.Organizations.Reporting;
using GhaylStack.Modules.Organizations.Features.v1.RevokeScopeGrant;
using GhaylStack.Modules.Organizations.Features.v1.AddScopeGrant;
using GhaylStack.Modules.Organizations.Features.v1.EndMembership;
using GhaylStack.Modules.Organizations.Features.v1.AddMembership;
using GhaylStack.Modules.Organizations.Features.v1.SetUnitActivity;
using GhaylStack.Modules.Organizations.Features.v1.MoveUnit;
using GhaylStack.Modules.Organizations.Features.v1.UpdateUnit;
using GhaylStack.Modules.Organizations.Features.v1.CreateUnit;
using GhaylStack.Modules.Organizations.Features.v1.SaveUnitType;
using GhaylStack.Modules.Organizations.Features.v1.GetUnitHistory;
using GhaylStack.Modules.Organizations.Features.v1.GetScopeGrants;
using GhaylStack.Modules.Organizations.Features.v1.GetMemberships;
using GhaylStack.Modules.Organizations.Features.v1.GetUnit;
using GhaylStack.Modules.Organizations.Features.v1.GetUnitTree;
using GhaylStack.Modules.Organizations.Features.v1.SearchUnits;
using GhaylStack.Modules.Organizations.Features.v1.ListUnitTypes;
using GhaylStack.Modules.Organizations.Features.v1.GetOrganizationCapabilities;
using Asp.Versioning;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Organizations.Authorization;
using GhaylStack.Modules.Organizations.Contracts;
using GhaylStack.Modules.Organizations.Contracts.Authorization;
using GhaylStack.Modules.Organizations.Data;
using GhaylStack.Modules.Organizations.Features;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

[assembly: GhaylModule(typeof(GhaylStack.Modules.Organizations.OrganizationsModule), 900)]

namespace GhaylStack.Modules.Organizations;

public sealed class OrganizationsModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddScoped<IReportDirectoryScope, DirectoryScope>();
        PermissionConstants.Register(OrganizationsPermissions.All);
        builder.Services.AddGhaylDbContext<OrganizationsDbContext>();
        builder.Services.AddScoped<IDbInitializer, OrganizationsDbInitializer>();
        builder.Services.AddScoped<OrganizationAccess>();
        builder.Services.AddScoped<IOrganizationAccess>(sp => sp.GetRequiredService<OrganizationAccess>());
        builder.Services.AddScoped<IOrganizationDuty>(sp => sp.GetRequiredService<OrganizationAccess>());
        builder.Services.AddScoped<IOrganizationParticipants>(sp => sp.GetRequiredService<OrganizationAccess>());
        builder.Services.AddScoped<OrganizationWriter>();
        builder.Services.AddHealthChecks().AddDbContextCheck<OrganizationsDbContext>("db:organizations");
    }

    public void ConfigureMiddleware(IApplicationBuilder app) { }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        var versionSet = endpoints.NewApiVersionSet().HasApiVersion(new ApiVersion(1)).ReportApiVersions().Build();
        var group = endpoints.MapGroup("api/v{version:apiVersion}/organizations")
            .WithTags("Organizations").WithApiVersionSet(versionSet).RequireAuthorization();

        group.MapGetOrganizationCapabilitiesEndpoint();
        group.MapListUnitTypesEndpoint();
        group.MapSearchUnitsEndpoint();
        group.MapGetUnitTreeEndpoint();
        group.MapGetUnitEndpoint();
        group.MapGetMembershipsEndpoint();
        group.MapGetScopeGrantsEndpoint();
        group.MapGetUnitHistoryEndpoint();
        group.MapSetUnitTypeEndpoint();
        group.MapCreateUnitEndpoint();
        group.MapUpdateUnitEndpoint();
        group.MapSetUnitParentEndpoint();
        group.MapSetUnitActivityEndpoint();
        group.MapAddMembershipEndpoint();
        group.MapEndMembershipEndpoint();
        group.MapAddScopeGrantEndpoint();
        group.MapRevokeScopeGrantEndpoint();
    }
}
