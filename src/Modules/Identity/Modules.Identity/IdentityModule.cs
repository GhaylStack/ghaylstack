using Asp.Versioning;
using Asp.Versioning.Builder;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Identity.Authorization;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1.Groups.AddUsersToGroup;
using GhaylStack.Modules.Identity.Features.v1.Groups.CreateGroup;
using GhaylStack.Modules.Identity.Features.v1.Groups.DeleteGroup;
using GhaylStack.Modules.Identity.Features.v1.Groups.GetGroupById;
using GhaylStack.Modules.Identity.Features.v1.Groups.GetGroupMembers;
using GhaylStack.Modules.Identity.Features.v1.Groups.GetGroups;
using GhaylStack.Modules.Identity.Features.v1.Groups.RemoveUserFromGroup;
using GhaylStack.Modules.Identity.Features.v1.Groups.UpdateGroup;
using GhaylStack.Modules.Identity.Features.v1.Impersonation.EndImpersonation;
using GhaylStack.Modules.Identity.Features.v1.Impersonation.GetImpersonationGrants;
using GhaylStack.Modules.Identity.Features.v1.Impersonation.RevokeImpersonationGrant;
using GhaylStack.Modules.Identity.Features.v1.Impersonation.StartImpersonation;
using GhaylStack.Modules.Identity.Features.v1.Permissions.GetPermissionCatalog;
using GhaylStack.Modules.Identity.Features.v1.Roles;
using GhaylStack.Modules.Identity.Features.v1.Roles.DeleteRole;
using GhaylStack.Modules.Identity.Features.v1.Roles.GetRoleById;
using GhaylStack.Modules.Identity.Features.v1.Roles.GetRoles;
using GhaylStack.Modules.Identity.Features.v1.Roles.GetRoleWithPermissions;
using GhaylStack.Modules.Identity.Features.v1.Roles.UpdateRolePermissions;
using GhaylStack.Modules.Identity.Features.v1.Roles.UpsertRole;
using GhaylStack.Modules.Identity.Features.v1.Sessions.AdminRevokeAllSessions;
using GhaylStack.Modules.Identity.Features.v1.Sessions.AdminRevokeSession;
using GhaylStack.Modules.Identity.Features.v1.Sessions.GetMySessions;
using GhaylStack.Modules.Identity.Features.v1.Sessions.GetTenantSessions;
using GhaylStack.Modules.Identity.Features.v1.Sessions.GetUserSessions;
using GhaylStack.Modules.Identity.Features.v1.Sessions.RevokeAllSessions;
using GhaylStack.Modules.Identity.Features.v1.Sessions.RevokeSession;
using GhaylStack.Modules.Identity.Features.v1.Tokens.RefreshToken;
using GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;
using GhaylStack.Modules.Identity.Features.v1.TwoFactor.Disable;
using GhaylStack.Modules.Identity.Features.v1.TwoFactor.Enroll;
using GhaylStack.Modules.Identity.Features.v1.TwoFactor.VerifyEnroll;
using GhaylStack.Modules.Identity.Features.v1.Users.AdminConfirmEmail;
using GhaylStack.Modules.Identity.Features.v1.Users.AssignUserRoles;
using GhaylStack.Modules.Identity.Features.v1.Users.ChangePassword;
using GhaylStack.Modules.Identity.Features.v1.Users.ConfirmEmail;
using GhaylStack.Modules.Identity.Features.v1.Users.DeleteUser;
using GhaylStack.Modules.Identity.Features.v1.Users.ForgotPassword;
using GhaylStack.Modules.Identity.Features.v1.Users.GetUserById;
using GhaylStack.Modules.Identity.Features.v1.Users.GetUserGroups;
using GhaylStack.Modules.Identity.Features.v1.Users.GetUserPermissions;
using GhaylStack.Modules.Identity.Features.v1.Users.GetUserProfile;
using GhaylStack.Modules.Identity.Features.v1.Users.GetUserRoles;
using GhaylStack.Modules.Identity.Features.v1.Users.GetUsers;
using GhaylStack.Modules.Identity.Features.v1.Users.RegisterUser;
using GhaylStack.Modules.Identity.Features.v1.Users.ResendConfirmationEmail;
using GhaylStack.Modules.Identity.Features.v1.Users.ResetPassword;
using GhaylStack.Modules.Identity.Features.v1.Users.SearchUsers;
using GhaylStack.Modules.Identity.Features.v1.Users.SelfRegistration;
using GhaylStack.Modules.Identity.Features.v1.Users.SetProfileImage;
using GhaylStack.Modules.Identity.Features.v1.Users.ToggleUserStatus;
using GhaylStack.Modules.Identity.Features.v1.Users.UpdateUser;
using GhaylStack.Modules.Identity.Reporting;
using GhaylStack.Modules.Identity.Services;
using GhaylStack.Modules.Reporting.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace GhaylStack.Modules.Identity;

public class IdentityModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        PermissionConstants.Register(IdentityPermissions.All);
        var services = builder.Services;
        BindSettings(services, builder.Configuration);
        AddPersistence(services, builder.Configuration);
        AddAccountSecurity(services);
        services.AddSingleton<IdentityMetrics>();

        Append(IdentityRegistrations.ScopedRequestState());
        Append(IdentityRegistrations.ScopedOperations());
        Append(IdentityRegistrations.ScopedProviders());
        Append(IdentityRegistrations.TransientUsersAndRoles());
        Append(IdentityRegistrations.SynchronizationAndCleanup());
        services.AddIntegrationEventHandlers(typeof(IdentityModule).Assembly);

        void Append(IEnumerable<ServiceDescriptor> entries)
        {
            foreach (var entry in entries)
            {
                services.Add(entry);
            }
        }
    }

    private static void BindSettings(IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<PermissionSyncOptions>(configuration.GetSection(PermissionSyncOptions.SectionName));
        services.Configure<TenantGraceOptions>(configuration.GetSection(TenantGraceOptions.SectionName));
        services.Configure<PasswordPolicyOptions>(configuration.GetSection("PasswordPolicy"));
        services.AddOptions<TwoFactorOptions>()
            .Bind(configuration.GetSection(nameof(TwoFactorOptions)))
            .ValidateDataAnnotations()
            .ValidateOnStart();
    }

    private static void AddPersistence(IServiceCollection services, IConfiguration configuration)
    {
        services.AddGhaylDbContext<IdentityDbContext>();
        services.AddScoped<IDbInitializer, IdentityDbInitializer>();
        services.AddHealthChecks()
            .AddDbContextCheck<IdentityDbContext>("db:identity", failureStatus: HealthStatus.Unhealthy);
        services.AddGhaylStorage(configuration);
    }

    private static void AddAccountSecurity(IServiceCollection services)
    {
        services.AddIdentity<GhaylUser, GhaylRole>(SetAccountDefaults)
            .AddEntityFrameworkStores<IdentityDbContext>()
            .AddDefaultTokenProviders();

        // Establish the bearer defaults and permission policies after Identity adds its cookies.
        services.ConfigureJwtAuth();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, PathAwareAuthorizationHandler>();
        services.Configure<HubOptions>(options => options.AddFilter<SessionHubFilter>());
    }

    private static void SetAccountDefaults(IdentityOptions options)
    {
        options.User.RequireUniqueEmail = true;
        var password = options.Password;
        password.RequiredLength = IdentityModuleConstants.PasswordLength;
        password.RequireUppercase = true;
        password.RequireLowercase = true;
        password.RequireDigit = true;
        password.RequireNonAlphanumeric = false;

        var lockout = options.Lockout;
        lockout.AllowedForNewUsers = true;
        lockout.MaxFailedAccessAttempts = 5;
        lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var version = new ApiVersion(1, 0);
        var supported = endpoints.NewApiVersionSet()
            .HasApiVersion(version)
            .ReportApiVersions()
            .Build();
        var identity = endpoints.MapGroup("api/v{version:apiVersion}/identity");
        identity.WithApiVersionSet(supported).MapToApiVersion(version).WithTags("Identity");

        MapAuthentication(identity);
        MapSelfService(identity);
        identity.MapMobileSessions();
        MapSessions(identity);
        MapImpersonation(identity);
        MapUsers(identity);
        MapGroups(identity);
        MapRolesAndPermissions(identity);
    }

    private static void MapAuthentication(IEndpointRouteBuilder routes)
    {
        const string limiter = "auth";
        routes.MapGenerateTokenEndpoint().AllowAnonymous().RequireRateLimiting(limiter);
        routes.MapRefreshTokenEndpoint().AllowAnonymous().RequireRateLimiting(limiter);
        routes.MapSelfRegisterUserEndpoint().RequireRateLimiting(limiter);
        routes.MapResendConfirmationEmailEndpoint().RequireRateLimiting(limiter);
        routes.MapConfirmEmailEndpoint().RequireRateLimiting(limiter);
        routes.MapForgotPasswordEndpoint().RequireRateLimiting(limiter);
        routes.MapResetPasswordEndpoint().RequireRateLimiting(limiter);
    }

    private static void MapSelfService(IEndpointRouteBuilder routes)
    {
        routes.MapGetMeEndpoint();
        routes.MapSetProfileImageEndpoint();
        routes.MapChangePasswordEndpoint();
        routes.MapGetCurrentUserPermissionsEndpoint();
        routes.MapEnrollTwoFactorEndpoint();
        routes.MapVerifyEnrollTwoFactorEndpoint();
        routes.MapDisableTwoFactorEndpoint();
    }

    private static void MapSessions(IEndpointRouteBuilder routes)
    {
        routes.MapGetMySessionsEndpoint();
        routes.MapRevokeSessionEndpoint();
        routes.MapRevokeAllSessionsEndpoint();

        routes.MapGetUserSessionsEndpoint();
        routes.MapGetTenantSessionsEndpoint();
        routes.MapAdminRevokeSessionEndpoint();
        routes.MapAdminRevokeAllSessionsEndpoint();
    }

    private static void MapImpersonation(IEndpointRouteBuilder routes)
    {
        routes.MapStartImpersonationEndpoint();
        routes.MapEndImpersonationEndpoint();
        routes.MapGetImpersonationGrantsEndpoint();
        routes.MapRevokeImpersonationGrantEndpoint();
    }

    private static void MapUsers(IEndpointRouteBuilder routes)
    {
        routes.MapGetUsersListEndpoint();
        routes.MapSearchUsersEndpoint();
        routes.MapGetUserByIdEndpoint();
        routes.MapRegisterUserEndpoint();
        routes.MapAdminConfirmEmailEndpoint();
        routes.MapUpdateUserEndpoint();
        routes.MapToggleUserStatusEndpoint();
        routes.MapDeleteUserEndpoint();
        routes.MapGetUserRolesEndpoint();
        routes.MapAssignUserRolesEndpoint();
        routes.MapGetUserGroupsEndpoint();
    }

    private static void MapGroups(IEndpointRouteBuilder routes)
    {
        routes.MapGetGroupsEndpoint();
        routes.MapGetGroupByIdEndpoint();
        routes.MapCreateGroupEndpoint();
        routes.MapUpdateGroupEndpoint();
        routes.MapDeleteGroupEndpoint();
        routes.MapGetGroupMembersEndpoint();
        routes.MapAddUsersToGroupEndpoint();
        routes.MapRemoveUserFromGroupEndpoint();
    }

    private static void MapRolesAndPermissions(IEndpointRouteBuilder routes)
    {
        routes.MapGetRolesEndpoint();
        routes.MapGetRoleByIdEndpoint();
        routes.MapCreateOrUpdateRoleEndpoint();
        routes.MapDeleteRoleEndpoint();
        routes.MapGetPermissionCatalogEndpoint();
        routes.MapGetRolePermissionsEndpoint();
        routes.MapUpdateRolePermissionsEndpoint();
    }
}

internal static class IdentityRegistrations
{
    // Resolve the primary contract inside the active scope so host overrides reach every consumer.
    internal static ServiceDescriptor[] ScopedRequestState() =>
    [
        ServiceDescriptor.Scoped<ICurrentUserService, CurrentUserService>(),
        ServiceDescriptor.Scoped<ICurrentUser>(static scope =>
            (ICurrentUser)scope.GetRequiredService<ICurrentUserService>()),
        ServiceDescriptor.Scoped<ICurrentUserInitializer>(static scope =>
            (ICurrentUserInitializer)scope.GetRequiredService<ICurrentUserService>()),
        ServiceDescriptor.Scoped<IRequestContextService, RequestContextService>(),
        ServiceDescriptor.Scoped<IRequestContext>(static scope =>
            (IRequestContext)scope.GetRequiredService<IRequestContextService>())
    ];

    internal static ServiceDescriptor[] ScopedOperations() =>
    [
        ServiceDescriptor.Scoped<IIdentityService, IdentityService>(),
        ServiceDescriptor.Scoped<ITokenService, TokenService>(),
        ServiceDescriptor.Scoped<IImpersonationGrantService, ImpersonationGrantService>(),
        ServiceDescriptor.Scoped<ISessionService, SessionService>(),
        ServiceDescriptor.Scoped<IGroupRoleService, GroupRoleService>(),
        ServiceDescriptor.Scoped<IMobileNotificationDelivery, MobileNotificationDelivery>(),
        ServiceDescriptor.Scoped<IPasswordExpiryService, PasswordExpiryService>(),
        ServiceDescriptor.Scoped<IPasswordHistoryService, PasswordHistoryService>()
    ];

    internal static ServiceDescriptor[] ScopedProviders() =>
    [
        ServiceDescriptor.Scoped<IQuotaGaugeProvider, UserCountQuotaGaugeProvider>(),
        ServiceDescriptor.Scoped<IReportDataProvider, DirectoryReportProvider>()
    ];

    internal static ServiceDescriptor[] TransientUsersAndRoles() =>
    [
        ServiceDescriptor.Transient<IUserRegistrationService, UserRegistrationService>(),
        ServiceDescriptor.Transient<IUserProfileService, UserProfileService>(),
        ServiceDescriptor.Transient<IUserStatusService, UserStatusService>(),
        ServiceDescriptor.Transient<IUserRoleService, UserRoleService>(),
        ServiceDescriptor.Transient<IUserPasswordService, UserPasswordService>(),
        ServiceDescriptor.Transient<IUserPermissionService, UserPermissionService>(),
        ServiceDescriptor.Transient<IUserService, UserService>(),
        ServiceDescriptor.Transient<IRoleService, RoleService>()
    ];

    internal static ServiceDescriptor[] SynchronizationAndCleanup() =>
    [
        ServiceDescriptor.Scoped<RolePermissionSyncer, RolePermissionSyncer>(),
        ServiceDescriptor.Singleton<IHostedService, RolePermissionSyncHostedService>(),
        ServiceDescriptor.Singleton<IHostedService, SessionCleanupHostedService>()
    ];
}
