using Asp.Versioning;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Organizations.Authorization;
using GhaylStack.Modules.Organizations.Contracts;
using GhaylStack.Modules.Organizations.Contracts.Authorization;
using GhaylStack.Modules.Organizations.Data;
using GhaylStack.Modules.Organizations.Features;
using GhaylStack.Modules.Organizations.Features.v1.AddMembership;
using GhaylStack.Modules.Organizations.Features.v1.AddScopeGrant;
using GhaylStack.Modules.Organizations.Features.v1.CreateUnit;
using GhaylStack.Modules.Organizations.Features.v1.EndMembership;
using GhaylStack.Modules.Organizations.Features.v1.GetMemberships;
using GhaylStack.Modules.Organizations.Features.v1.GetOrganizationCapabilities;
using GhaylStack.Modules.Organizations.Features.v1.GetScopeGrants;
using GhaylStack.Modules.Organizations.Features.v1.GetUnit;
using GhaylStack.Modules.Organizations.Features.v1.GetUnitHistory;
using GhaylStack.Modules.Organizations.Features.v1.GetUnitTree;
using GhaylStack.Modules.Organizations.Features.v1.ListUnitTypes;
using GhaylStack.Modules.Organizations.Features.v1.MoveUnit;
using GhaylStack.Modules.Organizations.Features.v1.RevokeScopeGrant;
using GhaylStack.Modules.Organizations.Features.v1.SaveUnitType;
using GhaylStack.Modules.Organizations.Features.v1.SearchUnits;
using GhaylStack.Modules.Organizations.Features.v1.SetUnitActivity;
using GhaylStack.Modules.Organizations.Features.v1.UpdateUnit;
using GhaylStack.Modules.Organizations.Reporting;
using GhaylStack.Modules.Reporting.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

[assembly: GhaylModule(typeof(GhaylStack.Modules.Organizations.OrganizationsModule), order: 900)]

namespace GhaylStack.Modules.Organizations;

public sealed class OrganizationsModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        PermissionConstants.Register(OrganizationsPermissions.All);

        var services = builder.Services;
        services.AddScoped<IReportDirectoryScope, DirectoryScope>();
        services.AddGhaylDbContext<OrganizationsDbContext>();
        services.AddScoped<IDbInitializer, OrganizationsDbInitializer>();

        // All three contracts must see the same caller and organization scope.
        services.AddScoped<OrganizationAccess>();
        services.AddScoped<IOrganizationAccess>(static sp => sp.GetRequiredService<OrganizationAccess>());
        services.AddScoped<IOrganizationDuty>(static sp => sp.GetRequiredService<OrganizationAccess>());
        services.AddScoped<IOrganizationParticipants>(static sp => sp.GetRequiredService<OrganizationAccess>());
        services.AddScoped<OrganizationWriter>();
        services.AddHealthChecks().AddDbContextCheck<OrganizationsDbContext>("db:organizations");
    }

    public void ConfigureMiddleware(IApplicationBuilder app)
    {
        // Authentication and tenant selection are provided by the host.
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var versions = endpoints.NewApiVersionSet()
            .HasApiVersion(new ApiVersion(majorVersion: 1))
            .ReportApiVersions()
            .Build();

        var directory = endpoints.MapGroup("api/v{version:apiVersion}/organizations")
            .WithApiVersionSet(versions)
            .WithTags("Organizations")
            .RequireAuthorization();

        directory.MapGetOrganizationCapabilitiesEndpoint();
        directory.MapListUnitTypesEndpoint();
        directory.MapSearchUnitsEndpoint();
        directory.MapGetUnitTreeEndpoint();
        directory.MapGetUnitEndpoint();
        directory.MapGetMembershipsEndpoint();
        directory.MapGetScopeGrantsEndpoint();
        directory.MapGetUnitHistoryEndpoint();

        directory.MapSetUnitTypeEndpoint();
        directory.MapCreateUnitEndpoint();
        directory.MapUpdateUnitEndpoint();
        directory.MapSetUnitParentEndpoint();
        directory.MapSetUnitActivityEndpoint();
        directory.MapAddMembershipEndpoint();
        directory.MapEndMembershipEndpoint();
        directory.MapAddScopeGrantEndpoint();
        directory.MapRevokeScopeGrantEndpoint();
    }
}
