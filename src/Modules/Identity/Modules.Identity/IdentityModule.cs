using Asp.Versioning;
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
using GhaylStack.Modules.Identity.Features.v1.Roles.GetRoleWithPermissions;
using GhaylStack.Modules.Identity.Features.v1.Roles.GetRoles;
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
        var config = builder.Configuration;
        services.Configure<PermissionSyncOptions>(config.GetSection(PermissionSyncOptions.SectionName));
        services.Configure<TenantGraceOptions>(config.GetSection(TenantGraceOptions.SectionName));
        services.Configure<PasswordPolicyOptions>(config.GetSection("PasswordPolicy"));
        services.AddOptions<TwoFactorOptions>()
            .Bind(config.GetSection(nameof(TwoFactorOptions)))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddGhaylDbContext<IdentityDbContext>();
        services.AddScoped<IDbInitializer, IdentityDbInitializer>();
        services.AddHealthChecks().AddDbContextCheck<IdentityDbContext>("db:identity", HealthStatus.Unhealthy);
        services.AddGhaylStorage(config);

        services.AddIdentity<GhaylUser, GhaylRole>(ConfigureAccountPolicy)
            .AddEntityFrameworkStores<IdentityDbContext>()
            .AddDefaultTokenProviders();
        services.ConfigureJwtAuth();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, PathAwareAuthorizationHandler>();
        services.Configure<HubOptions>(static options => options.AddFilter<SessionHubFilter>());
        services.AddSingleton<IdentityMetrics>();

        // The middleware populates these objects before handlers read them within the same request.
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<ICurrentUser>(static sp => sp.GetRequiredService<ICurrentUserService>());
        services.AddScoped<ICurrentUserInitializer>(static sp => sp.GetRequiredService<ICurrentUserService>());
        services.AddScoped<IRequestContextService, RequestContextService>();
        services.AddScoped<IRequestContext>(static sp => sp.GetRequiredService<IRequestContextService>());

        services.AddScoped<IIdentityService, IdentityService>();
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IImpersonationGrantService, ImpersonationGrantService>();
        services.AddScoped<ISessionService, SessionService>();
        services.AddScoped<IGroupRoleService, GroupRoleService>();
        services.AddScoped<IMobileNotificationDelivery, MobileNotificationDelivery>();
        services.AddScoped<IPasswordExpiryService, PasswordExpiryService>();
        services.AddScoped<IPasswordHistoryService, PasswordHistoryService>();
        services.AddScoped<IQuotaGaugeProvider, UserCountQuotaGaugeProvider>();
        services.AddScoped<IReportDataProvider, DirectoryReportProvider>();

        services.AddTransient<IUserRegistrationService, UserRegistrationService>();
        services.AddTransient<IUserProfileService, UserProfileService>();
        services.AddTransient<IUserStatusService, UserStatusService>();
        services.AddTransient<IUserRoleService, UserRoleService>();
        services.AddTransient<IUserPasswordService, UserPasswordService>();
        services.AddTransient<IUserPermissionService, UserPermissionService>();
        services.AddTransient<IUserService, UserService>();
        services.AddTransient<IRoleService, RoleService>();

        services.AddScoped<RolePermissionSyncer>();
        services.AddHostedService<RolePermissionSyncHostedService>();
        services.AddHostedService<SessionCleanupHostedService>();
        services.AddIntegrationEventHandlers(typeof(IdentityModule).Assembly);
    }

    private static void ConfigureAccountPolicy(IdentityOptions options)
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = IdentityModuleConstants.PasswordLength;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireDigit = true;
        options.Password.RequireNonAlphanumeric = false;
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var version = new ApiVersion(1);
        var versions = endpoints.NewApiVersionSet().HasApiVersion(version).ReportApiVersions().Build();
        var identity = endpoints.MapGroup("api/v{version:apiVersion}/identity")
            .WithApiVersionSet(versions)
            .MapToApiVersion(version)
            .WithTags("Identity");

        const string auth = "auth";
        identity.MapGenerateTokenEndpoint().AllowAnonymous().RequireRateLimiting(auth);
        identity.MapRefreshTokenEndpoint().AllowAnonymous().RequireRateLimiting(auth);
        identity.MapSelfRegisterUserEndpoint().RequireRateLimiting(auth);
        identity.MapResendConfirmationEmailEndpoint().RequireRateLimiting(auth);
        identity.MapConfirmEmailEndpoint().RequireRateLimiting(auth);
        identity.MapForgotPasswordEndpoint().RequireRateLimiting(auth);
        identity.MapResetPasswordEndpoint().RequireRateLimiting(auth);

        identity.MapGetMeEndpoint();
        identity.MapSetProfileImageEndpoint();
        identity.MapChangePasswordEndpoint();
        identity.MapGetCurrentUserPermissionsEndpoint();
        identity.MapEnrollTwoFactorEndpoint();
        identity.MapVerifyEnrollTwoFactorEndpoint();
        identity.MapDisableTwoFactorEndpoint();

        identity.MapMobileSessions();
        identity.MapGetMySessionsEndpoint();
        identity.MapRevokeSessionEndpoint();
        identity.MapRevokeAllSessionsEndpoint();
        identity.MapGetUserSessionsEndpoint();
        identity.MapGetTenantSessionsEndpoint();
        identity.MapAdminRevokeSessionEndpoint();
        identity.MapAdminRevokeAllSessionsEndpoint();

        identity.MapStartImpersonationEndpoint();
        identity.MapEndImpersonationEndpoint();
        identity.MapGetImpersonationGrantsEndpoint();
        identity.MapRevokeImpersonationGrantEndpoint();

        identity.MapGetUsersListEndpoint();
        identity.MapSearchUsersEndpoint();
        identity.MapGetUserByIdEndpoint();
        identity.MapRegisterUserEndpoint();
        identity.MapAdminConfirmEmailEndpoint();
        identity.MapUpdateUserEndpoint();
        identity.MapToggleUserStatusEndpoint();
        identity.MapDeleteUserEndpoint();
        identity.MapGetUserRolesEndpoint();
        identity.MapAssignUserRolesEndpoint();
        identity.MapGetUserGroupsEndpoint();

        identity.MapGetGroupsEndpoint();
        identity.MapGetGroupByIdEndpoint();
        identity.MapCreateGroupEndpoint();
        identity.MapUpdateGroupEndpoint();
        identity.MapDeleteGroupEndpoint();
        identity.MapGetGroupMembersEndpoint();
        identity.MapAddUsersToGroupEndpoint();
        identity.MapRemoveUserFromGroupEndpoint();

        identity.MapGetRolesEndpoint();
        identity.MapGetRoleByIdEndpoint();
        identity.MapCreateOrUpdateRoleEndpoint();
        identity.MapDeleteRoleEndpoint();
        identity.MapGetPermissionCatalogEndpoint();
        identity.MapGetRolePermissionsEndpoint();
        identity.MapUpdateRolePermissionsEndpoint();
    }
}
