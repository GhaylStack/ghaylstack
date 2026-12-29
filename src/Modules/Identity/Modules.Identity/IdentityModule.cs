using GhaylStack.Modules.Reporting.Contracts;
using GhaylStack.Modules.Identity.Reporting;
using Asp.Versioning;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Local;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Identity.Authorization;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using Microsoft.AspNetCore.SignalR;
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
using GhaylStack.Modules.Identity.Features.v1.Users.AssignUserRoles;
using GhaylStack.Modules.Identity.Features.v1.Users.ChangePassword;
using GhaylStack.Modules.Identity.Features.v1.Users.AdminConfirmEmail;
using GhaylStack.Modules.Identity.Features.v1.Users.ConfirmEmail;
using GhaylStack.Modules.Identity.Features.v1.Users.ResendConfirmationEmail;
using GhaylStack.Modules.Identity.Features.v1.Users.DeleteUser;
using GhaylStack.Modules.Identity.Features.v1.Users.ForgotPassword;
using GhaylStack.Modules.Identity.Features.v1.Users.GetUserById;
using GhaylStack.Modules.Identity.Features.v1.Users.GetUserGroups;
using GhaylStack.Modules.Identity.Features.v1.Users.GetUserPermissions;
using GhaylStack.Modules.Identity.Features.v1.Users.GetUserProfile;
using GhaylStack.Modules.Identity.Features.v1.Users.GetUserRoles;
using GhaylStack.Modules.Identity.Features.v1.Users.GetUsers;
using GhaylStack.Modules.Identity.Features.v1.Users.RegisterUser;
using GhaylStack.Modules.Identity.Features.v1.Users.ResetPassword;
using GhaylStack.Modules.Identity.Features.v1.Users.SearchUsers;
using GhaylStack.Modules.Identity.Features.v1.Users.SelfRegistration;
using GhaylStack.Modules.Identity.Features.v1.Users.SetProfileImage;
using GhaylStack.Modules.Identity.Features.v1.Users.ToggleUserStatus;
using GhaylStack.Modules.Identity.Features.v1.Users.UpdateUser;
using GhaylStack.Modules.Identity.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Routing;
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
        builder.Services.AddScoped<IReportDataProvider, DirectoryReportProvider>();

        GhaylStack.Framework.Shared.Constants.PermissionConstants.Register(
            GhaylStack.Modules.Identity.Contracts.Authorization.IdentityPermissions.All);

        var services = builder.Services;
        services.Configure<PermissionSyncOptions>(builder.Configuration.GetSection(PermissionSyncOptions.SectionName));
        services.AddScoped<RolePermissionSyncer>();
        services.AddHostedService<RolePermissionSyncHostedService>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, PathAwareAuthorizationHandler>();
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<ICurrentUserService>());
        services.AddScoped<ICurrentUserInitializer>(sp => sp.GetRequiredService<ICurrentUserService>());
        services.AddScoped<IRequestContextService, RequestContextService>();
        services.AddScoped<IRequestContext>(sp => sp.GetRequiredService<IRequestContextService>());
        services.Configure<HubOptions>(options => options.AddFilter<SessionHubFilter>());
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IImpersonationGrantService, ImpersonationGrantService>();

        // User services - focused single-responsibility services
        services.AddTransient<IUserRegistrationService, UserRegistrationService>();
        services.AddTransient<IUserProfileService, UserProfileService>();
        services.AddTransient<IUserStatusService, UserStatusService>();
        services.AddTransient<IUserRoleService, UserRoleService>();
        services.AddTransient<IUserPasswordService, UserPasswordService>();
        services.AddTransient<IUserPermissionService, UserPermissionService>();

        // Facade for backward compatibility
        services.AddTransient<IUserService, UserService>();

        services.AddTransient<IRoleService, RoleService>();
        services.AddGhaylStorage(builder.Configuration);
        services.AddScoped<IIdentityService, IdentityService>();
        services.AddGhaylDbContext<IdentityDbContext>();
        // Eventing itself is bootstrapped by the host (AddEventingCore) — the outbox is framework
        // infrastructure, not Identity's. Handler registration stays per module.
        services.AddIntegrationEventHandlers(typeof(IdentityModule).Assembly);
        builder.Services.AddHealthChecks()
            .AddDbContextCheck<IdentityDbContext>(
                name: "db:identity",
                failureStatus: HealthStatus.Unhealthy);
        services.AddScoped<IDbInitializer, IdentityDbInitializer>();

        // Configure password policy options
        services.Configure<PasswordPolicyOptions>(builder.Configuration.GetSection("PasswordPolicy"));

        // Tenant subscription grace period (shared "Billing" section) — used by the login expiry check.
        services.Configure<TenantGraceOptions>(builder.Configuration.GetSection(TenantGraceOptions.SectionName));

        services.AddOptions<TwoFactorOptions>()
            .BindConfiguration(nameof(TwoFactorOptions))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // Register password history service
        services.AddScoped<IPasswordHistoryService, PasswordHistoryService>();

        // Register password expiry service
        services.AddScoped<IPasswordExpiryService, PasswordExpiryService>();

        // Register session service and background cleanup
        services.AddScoped<IMobileNotificationDelivery, MobileNotificationDelivery>();
        services.AddScoped<ISessionService, SessionService>();
        services.AddHostedService<SessionCleanupHostedService>();

        // Register group role service for group-derived permissions
        services.AddScoped<IGroupRoleService, GroupRoleService>();

        // Quota gauge: reports live user count per tenant for the Users quota.
        services.AddScoped<IQuotaGaugeProvider, UserCountQuotaGaugeProvider>();

        services.AddIdentity<GhaylUser, GhaylRole>(options =>
        {
            options.Password.RequiredLength = IdentityModuleConstants.PasswordLength;
            options.Password.RequireDigit = true;
            options.Password.RequireLowercase = true;
            options.Password.RequireNonAlphanumeric = false;
            options.Password.RequireUppercase = true;
            options.User.RequireUniqueEmail = true;

            // Account lockout: 5 consecutive failed logins → 15-minute lockout (applies to new users by default).
            // IdentityService's login flow drives AccessFailedAsync / IsLockedOutAsync.
            options.Lockout.AllowedForNewUsers = true;
            options.Lockout.MaxFailedAccessAttempts = 5;
            options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        })
           .AddEntityFrameworkStores<IdentityDbContext>()
           .AddDefaultTokenProviders();

        //metrics
        services.AddSingleton<IdentityMetrics>();

        services.ConfigureJwtAuth();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var apiVersionSet = endpoints.NewApiVersionSet()
            .HasApiVersion(new ApiVersion(1))
            .ReportApiVersions()
            .Build();

        var group = endpoints
            .MapGroup("api/v{version:apiVersion}/identity")
            .WithTags("Identity")
            .WithApiVersionSet(apiVersionSet);

        // tokens
        group.MapMobileSessions();
        group.MapGenerateTokenEndpoint().AllowAnonymous().RequireRateLimiting("auth");
        group.MapRefreshTokenEndpoint().AllowAnonymous().RequireRateLimiting("auth");

        // The outbox is dispatched by the framework's OutboxDispatcherHostedService (on by default), which now claims
        // rows with FOR UPDATE SKIP LOCKED so several instances can drain safely. This module still registers no
        // dispatcher of its own: the outbox is framework infrastructure, not Identity's.

        // roles
        group.MapGetRolesEndpoint();
        group.MapGetRoleByIdEndpoint();
        group.MapDeleteRoleEndpoint();
        group.MapGetRolePermissionsEndpoint();
        group.MapUpdateRolePermissionsEndpoint();
        group.MapCreateOrUpdateRoleEndpoint();

        // permission catalog — every permission registered with the host,
        // filtered to the caller's tenant context (root vs admin set)
        group.MapGetPermissionCatalogEndpoint();

        // users
        group.MapAssignUserRolesEndpoint();
        group.MapChangePasswordEndpoint();
        group.MapAdminConfirmEmailEndpoint();
        group.MapResendConfirmationEmailEndpoint().RequireRateLimiting("auth");
        group.MapConfirmEmailEndpoint().RequireRateLimiting("auth");
        group.MapDeleteUserEndpoint();
        group.MapGetUserByIdEndpoint();
        group.MapGetCurrentUserPermissionsEndpoint();
        group.MapGetMeEndpoint();
        group.MapGetUserRolesEndpoint();
        group.MapGetUsersListEndpoint();
        group.MapSearchUsersEndpoint();
        group.MapRegisterUserEndpoint();
        group.MapForgotPasswordEndpoint().RequireRateLimiting("auth");
        group.MapResetPasswordEndpoint().RequireRateLimiting("auth");
        group.MapSelfRegisterUserEndpoint().RequireRateLimiting("auth");
        group.MapToggleUserStatusEndpoint();
        group.MapUpdateUserEndpoint();
        group.MapSetProfileImageEndpoint();

        // sessions - user endpoints
        group.MapGetMySessionsEndpoint();
        group.MapRevokeSessionEndpoint();
        group.MapRevokeAllSessionsEndpoint();

        // sessions - admin endpoints
        group.MapGetTenantSessionsEndpoint();
        group.MapGetUserSessionsEndpoint();
        group.MapAdminRevokeSessionEndpoint();
        group.MapAdminRevokeAllSessionsEndpoint();

        // groups
        group.MapGetGroupsEndpoint();
        group.MapGetGroupByIdEndpoint();
        group.MapCreateGroupEndpoint();
        group.MapUpdateGroupEndpoint();
        group.MapDeleteGroupEndpoint();
        group.MapGetGroupMembersEndpoint();
        group.MapAddUsersToGroupEndpoint();
        group.MapRemoveUserFromGroupEndpoint();

        // user groups
        group.MapGetUserGroupsEndpoint();

        // impersonation
        group.MapStartImpersonationEndpoint();
        group.MapEndImpersonationEndpoint();
        group.MapGetImpersonationGrantsEndpoint();
        group.MapRevokeImpersonationGrantEndpoint();

        // two-factor authentication (TOTP)
        group.MapEnrollTwoFactorEndpoint();
        group.MapVerifyEnrollTwoFactorEndpoint();
        group.MapDisableTwoFactorEndpoint();
    }
}
