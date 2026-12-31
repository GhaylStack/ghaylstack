using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using Asp.Versioning;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Framework.Web.Auth;
using GhaylStack.Framework.Web.Frontend;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Identity;
using GhaylStack.Modules.Identity.Authorization;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Identity.Contracts.Events;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Events;
using GhaylStack.Modules.Identity.Features.v1.Roles;
using GhaylStack.Modules.Identity.Localization;
using GhaylStack.Modules.Identity.Reporting;
using GhaylStack.Modules.Identity.Services;
using GhaylStack.Modules.Reporting.Contracts;
using Mediator;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Identity.Tests.Acceptance;

public sealed class IdentityCompositionContractTests
{
    private sealed record Binding(Type Contract, Type Target, ServiceLifetime Lifetime);

    private static readonly Binding[] DirectoryServices =
    [
        new(typeof(IUserRegistrationService), typeof(UserRegistrationService), ServiceLifetime.Transient),
        new(typeof(IUserProfileService), typeof(UserProfileService), ServiceLifetime.Transient),
        new(typeof(IUserStatusService), typeof(UserStatusService), ServiceLifetime.Transient),
        new(typeof(IUserRoleService), typeof(UserRoleService), ServiceLifetime.Transient),
        new(typeof(IUserPasswordService), typeof(UserPasswordService), ServiceLifetime.Transient),
        new(typeof(IUserPermissionService), typeof(UserPermissionService), ServiceLifetime.Transient),
        new(typeof(IUserService), typeof(UserService), ServiceLifetime.Transient),
        new(typeof(IRoleService), typeof(RoleService), ServiceLifetime.Transient)
    ];

    private static readonly Binding[] RequestServices =
    [
        new(typeof(ICurrentUserService), typeof(CurrentUserService), ServiceLifetime.Scoped),
        new(typeof(IRequestContextService), typeof(RequestContextService), ServiceLifetime.Scoped),
        new(typeof(IIdentityService), typeof(IdentityService), ServiceLifetime.Scoped),
        new(typeof(ITokenService), typeof(TokenService), ServiceLifetime.Scoped),
        new(typeof(IImpersonationGrantService), typeof(ImpersonationGrantService), ServiceLifetime.Scoped),
        new(typeof(ISessionService), typeof(SessionService), ServiceLifetime.Scoped),
        new(typeof(IGroupRoleService), typeof(GroupRoleService), ServiceLifetime.Scoped),
        new(typeof(IMobileNotificationDelivery), typeof(MobileNotificationDelivery), ServiceLifetime.Scoped),
        new(typeof(IPasswordExpiryService), typeof(PasswordExpiryService), ServiceLifetime.Scoped),
        new(typeof(IPasswordHistoryService), typeof(PasswordHistoryService), ServiceLifetime.Scoped),
        new(typeof(IQuotaGaugeProvider), typeof(UserCountQuotaGaugeProvider), ServiceLifetime.Scoped),
        new(typeof(IReportDataProvider), typeof(DirectoryReportProvider), ServiceLifetime.Scoped)
    ];

    [Fact]
    public void Discovery_and_null_inputs_preserve_the_module_boundary()
    {
        var type = typeof(IdentityModule);
        var declaration = Assert.Single(type.Assembly.GetCustomAttributes<GhaylModuleAttribute>(),
            item => item.ModuleType == type);
        Assert.Equal(100, declaration.Order);
        Assert.True(type.IsPublic);
        Assert.False(type.IsSealed);
        var module = Assert.IsAssignableFrom<IModule>(Activator.CreateInstance(type));
        Assert.Throws<ArgumentNullException>("builder", () => module.ConfigureServices(null!));
        Assert.Throws<ArgumentNullException>("endpoints", () => module.MapEndpoints(null!));
    }

    [Fact]
    public void Partial_hosts_can_collect_ordered_registrations_and_share_the_permission_catalog()
    {
        using var config = new ConfigurationManager();
        var services = Compose(config);
        Binding[] expected = [.. RequestServices, .. DirectoryServices,
            new(typeof(RolePermissionSyncer), typeof(RolePermissionSyncer), ServiceLifetime.Scoped)];
        var selected = expected.Select(item => item.Contract).ToHashSet();
        var actual = services.Where(item => selected.Contains(item.ServiceType)).Select(item =>
        {
            Assert.False(item.IsKeyedService);
            Assert.NotNull(item.ImplementationType);
            return new Binding(item.ServiceType, item.ImplementationType, item.Lifetime);
        });
        Assert.Equal(expected, actual);

        foreach (var alias in new[] { typeof(ICurrentUser), typeof(ICurrentUserInitializer), typeof(IRequestContext) })
        {
            var descriptor = Assert.Single(services, item => item.ServiceType == alias);
            Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        }

        var previous = PermissionConstants.All;
        _ = Compose(config);
        var current = PermissionConstants.All;
        Assert.All(previous, item => Assert.Contains(item, current));
        Assert.All(IdentityPermissions.All, permission =>
            Assert.Single(current, item => item.Name == permission.Name));
    }

    [Fact]
    public void Directory_services_are_fresh_per_lookup_and_their_scoped_dependencies_are_request_local()
    {
        using var config = Settings();
        using var root = OfflineProvider(Compose(config));
        using var first = root.CreateScope();
        using var second = root.CreateScope();
        var request = first.ServiceProvider;

        foreach (var service in DirectoryServices)
        {
            var instance = request.GetRequiredService(service.Contract);
            Assert.IsType(service.Target, instance);
            Assert.NotSame(instance, request.GetRequiredService(service.Contract));
            Assert.NotSame(instance, second.ServiceProvider.GetRequiredService(service.Contract));
        }

        foreach (var service in RequestServices)
        {
            var instance = request.GetRequiredService(service.Contract);
            Assert.IsType(service.Target, instance);
            Assert.Same(instance, request.GetRequiredService(service.Contract));
            Assert.NotSame(instance, second.ServiceProvider.GetRequiredService(service.Contract));
        }

        Assert.Same(request.GetRequiredService<IdentityMetrics>(), second.ServiceProvider.GetRequiredService<IdentityMetrics>());
        Assert.NotSame(request.GetRequiredService<RolePermissionSyncer>(), second.ServiceProvider.GetRequiredService<RolePermissionSyncer>());
        Assert.Throws<InvalidOperationException>(() => root.GetRequiredService<IUserService>());
    }

    [Fact]
    public async Task Host_overrides_keep_prior_contributions_and_supply_the_effective_facade_dependency()
    {
        using var config = Settings();
        var earlier = Substitute.For<IUserPermissionService>();
        var replacement = Substitute.For<IUserPermissionService>();
        var services = Compose(config, collection => collection.AddSingleton(earlier));
        services.AddSingleton(replacement);
        using var root = OfflineProvider(services);
        using var scope = root.CreateScope();
        var request = scope.ServiceProvider;
        Assert.Collection(request.GetServices<IUserPermissionService>(),
            first => Assert.Same(earlier, first),
            middle => Assert.IsType<UserPermissionService>(middle),
            last => Assert.Same(replacement, last));
        Assert.Same(replacement, request.GetRequiredService<IUserPermissionService>());

        var token = TestContext.Current.CancellationToken;
        replacement.HasPermissionAsync("actor", IdentityPermissions.Roles.View, token).Returns(true);
        var facade = request.GetRequiredService<IUserService>();
        Assert.True(await facade.HasPermissionAsync("actor", IdentityPermissions.Roles.View, token));
        Assert.Empty(earlier.ReceivedCalls());
    }

    [Fact]
    public async Task Middleware_initialization_is_visible_only_to_consumers_in_the_same_request()
    {
        using var config = Settings();
        var services = Compose(config);
        services.AddScoped<CurrentUserMiddleware>();
        services.AddScoped(_ => Substitute.For<IHttpContextAccessor>());
        using var root = services.BuildServiceProvider(validateScopes: true);
        using var first = root.CreateScope();
        using var second = root.CreateScope();
        var left = first.ServiceProvider;
        var right = second.ServiceProvider;
        var actor = left.GetRequiredService<ICurrentUser>();
        var initializer = left.GetRequiredService<ICurrentUserInitializer>();
        Assert.Same(actor, initializer);
        Assert.Same(actor, left.GetRequiredService<ICurrentUserService>());
        var request = left.GetRequiredService<IRequestContext>();
        Assert.Same(request, left.GetRequiredService<IRequestContextService>());
        Assert.Equal("web", request.ClientId);

        var subject = Guid.NewGuid();
        var context = new DefaultHttpContext { RequestServices = left, User = Principal(subject, "acme") };
        context.Request.Headers["X-Client-Id"] = "mobile";
        left.GetRequiredService<IHttpContextAccessor>().HttpContext = context;
        var reached = false;
        await left.GetRequiredService<CurrentUserMiddleware>().InvokeAsync(context, current =>
        {
            reached = true;
            var reader = current.RequestServices.GetRequiredService<ICurrentUserService>();
            Assert.True(reader.IsAuthenticated());
            Assert.Equal(subject, reader.GetUserId());
            Assert.Equal("acme", reader.GetTenant());
            Assert.Equal("mobile", current.RequestServices.GetRequiredService<IRequestContextService>().ClientId);
            return Task.CompletedTask;
        });
        Assert.True(reached);

        var other = right.GetRequiredService<ICurrentUserService>();
        Assert.NotSame(actor, other);
        Assert.False(other.IsAuthenticated());
        Assert.Equal(Guid.Empty, other.GetUserId());
        Assert.NotSame(request, right.GetRequiredService<IRequestContext>());
        Assert.Equal("web", right.GetRequiredService<IRequestContext>().ClientId);
        right.GetRequiredService<ICurrentUserInitializer>().SetCurrentUser(Principal(Guid.NewGuid(), "globex"));
        Assert.Equal("globex", right.GetRequiredService<ICurrentUser>().GetTenant());
        Assert.Equal("acme", actor.GetTenant());
        Assert.Equal(subject, actor.GetUserId());
        Assert.Equal("mobile", request.ClientId);
    }

    [Fact]
    public void Framework_aliases_follow_later_host_replacements_in_each_scope()
    {
        using var config = Settings();
        var services = Compose(config);
        services.AddScoped(_ => Substitute.For<ICurrentUserService>());
        services.AddScoped(_ => Substitute.For<IRequestContextService>());
        using var root = services.BuildServiceProvider(validateScopes: true);
        using var first = root.CreateScope();
        using var second = root.CreateScope();
        foreach (var scope in new[] { first, second })
        {
            var current = scope.ServiceProvider.GetRequiredService<ICurrentUserInitializer>();
            Assert.Same(current, scope.ServiceProvider.GetRequiredService<ICurrentUserService>());
            Assert.Same(current, scope.ServiceProvider.GetRequiredService<ICurrentUser>());
            Assert.Same(scope.ServiceProvider.GetRequiredService<IRequestContextService>(),
                scope.ServiceProvider.GetRequiredService<IRequestContext>());
        }
        Assert.NotSame(first.ServiceProvider.GetRequiredService<ICurrentUser>(), second.ServiceProvider.GetRequiredService<ICurrentUser>());
    }

    [Fact]
    public async Task Startup_uses_the_configured_sections_and_keeps_account_policy_separate_from_password_history()
    {
        using var config = Settings();
        config["PermissionSyncOptions:RemoveRevoked"] = "false";
        config["Billing:GracePeriodDays"] = "19";
        config["PasswordPolicy:PasswordHistoryCount"] = "0";
        config["PasswordPolicy:PasswordExpiryDays"] = "43";
        config["PasswordPolicy:PasswordExpiryWarningDays"] = "8";
        config["PasswordPolicy:EnforcePasswordExpiry"] = "false";
        config["TwoFactorOptions:Issuer"] = "Offline test";
        var services = Compose(config, collection => collection.Configure<IdentityOptions>(options =>
        {
            options.SignIn.RequireConfirmedEmail = true;
            options.Password.RequireUppercase = false;
            options.Password.RequireLowercase = false;
            options.Password.RequireDigit = false;
            options.Password.RequiredUniqueChars = 3;
            options.Lockout.AllowedForNewUsers = false;
            options.Lockout.MaxFailedAccessAttempts = 2;
        }));
        using var root = services.BuildServiceProvider();
        await root.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(TestContext.Current.CancellationToken);

        Assert.False(root.GetRequiredService<IOptions<PermissionSyncOptions>>().Value.RemoveRevoked);
        Assert.Equal(19, root.GetRequiredService<IOptions<TenantGraceOptions>>().Value.GracePeriodDays);
        Assert.Equal("Offline test", root.GetRequiredService<IOptions<TwoFactorOptions>>().Value.Issuer);
        var history = root.GetRequiredService<IOptions<PasswordPolicyOptions>>().Value;
        Assert.Equal(0, history.PasswordHistoryCount);
        Assert.Equal(43, history.PasswordExpiryDays);
        Assert.Equal(8, history.PasswordExpiryWarningDays);
        Assert.False(history.EnforcePasswordExpiry);

        var accounts = root.GetRequiredService<IOptions<IdentityOptions>>().Value;
        Assert.True(accounts.User.RequireUniqueEmail);
        Assert.Equal(10, accounts.Password.RequiredLength);
        Assert.True(accounts.Password.RequireUppercase);
        Assert.True(accounts.Password.RequireLowercase);
        Assert.True(accounts.Password.RequireDigit);
        Assert.False(accounts.Password.RequireNonAlphanumeric);
        Assert.True(accounts.Lockout.AllowedForNewUsers);
        Assert.Equal(5, accounts.Lockout.MaxFailedAccessAttempts);
        Assert.Equal(TimeSpan.FromMinutes(15), accounts.Lockout.DefaultLockoutTimeSpan);
        Assert.True(accounts.SignIn.RequireConfirmedEmail);
        Assert.Equal(3, accounts.Password.RequiredUniqueChars);
        Assert.Contains(TokenOptions.DefaultProvider, accounts.Tokens.ProviderMap.Keys);
        Assert.Contains(TokenOptions.DefaultEmailProvider, accounts.Tokens.ProviderMap.Keys);
        Assert.Contains(TokenOptions.DefaultPhoneProvider, accounts.Tokens.ProviderMap.Keys);
        Assert.Contains(TokenOptions.DefaultAuthenticatorProvider, accounts.Tokens.ProviderMap.Keys);
    }

    [Theory]
    [InlineData("TwoFactorOptions:Issuer", "  ", typeof(TwoFactorOptions))]
    [InlineData("JwtOptions:Audience", "", typeof(JwtOptions))]
    public async Task Invalid_options_fail_startup_without_starting_the_host(string key, string value, Type optionsType)
    {
        using var config = Settings();
        config[key] = value;
        using var root = Compose(config).BuildServiceProvider();
        var validator = root.GetRequiredService<IAsyncStartupValidator>();
        var error = await Assert.ThrowsAsync<OptionsValidationException>(async () =>
            await validator.ValidateAsync(TestContext.Current.CancellationToken).ConfigureAwait(true));
        Assert.Equal(optionsType, error.OptionsType);
    }

    [Fact]
    public async Task Bearer_policy_requires_both_authentication_and_the_endpoints_permission()
    {
        using var config = Settings();
        var services = Compose(config);
        var users = Substitute.For<IUserService>();
        services.AddSingleton(users);
        services.AddLogging();
        using var root = services.BuildServiceProvider(validateScopes: true);
        var schemes = root.GetRequiredService<IOptions<AuthenticationOptions>>().Value;
        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, schemes.DefaultAuthenticateScheme);
        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, schemes.DefaultChallengeScheme);
        var policies = root.GetRequiredService<IOptions<AuthorizationOptions>>().Value;
        var permission = policies.GetPolicy(PermissionConstants.RequiredPermissionPolicyName);
        Assert.NotNull(permission);
        Assert.Same(permission, policies.DefaultPolicy);
        Assert.Same(permission, policies.FallbackPolicy);
        Assert.Equal(JwtBearerDefaults.AuthenticationScheme, Assert.Single(permission.AuthenticationSchemes));
        Assert.Single(permission.Requirements.OfType<DenyAnonymousAuthorizationRequirement>());
        Assert.Single(permission.Requirements.OfType<PermissionAuthorizationRequirement>());
        Assert.IsType<PathAwareAuthorizationHandler>(root.GetRequiredService<IAuthorizationMiddlewareResultHandler>());

        using var scope = root.CreateScope();
        var authorize = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var subject = Guid.NewGuid();
        var actor = Principal(subject, "acme");
        var guarded = new Endpoint(null, new EndpointMetadataCollection(
            new RequiredPermissionAttribute(IdentityPermissions.Users.View)), "directory");
        var anonymous = await authorize.AuthorizeAsync(new ClaimsPrincipal(), new Endpoint(null, null, "other"), permission);
        Assert.False(anonymous.Succeeded);
        Assert.False((await authorize.AuthorizeAsync(actor, guarded, permission)).Succeeded);
        users.HasPermissionAsync(subject.ToString(), IdentityPermissions.Users.View, CancellationToken.None).Returns(true);
        Assert.True((await authorize.AuthorizeAsync(actor, guarded, permission)).Succeeded);
        Assert.False((await authorize.AuthorizeAsync(Principal(Guid.NewGuid(), "globex"), guarded, permission)).Succeeded);
    }

    [Fact]
    public void Infrastructure_contributes_stores_checks_workers_and_event_handlers_without_activating_them()
    {
        using var config = Settings();
        var services = Compose(config);
        Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, item => item.ServiceType == typeof(IdentityDbContext)).Lifetime);
        Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, item => item.ServiceType == typeof(IUserStore<GhaylUser>)).Lifetime);
        Assert.Equal(ServiceLifetime.Scoped, Assert.Single(services, item => item.ServiceType == typeof(IRoleStore<GhaylRole>)).Lifetime);
        Check<IDbInitializer, IdentityDbInitializer>(ServiceLifetime.Scoped);
        Check<IAuthorizationHandler, RequiredPermissionAuthorizationHandler>(ServiceLifetime.Scoped);
        Check<IAuthorizationMiddlewareResultHandler, PathAwareAuthorizationHandler>(ServiceLifetime.Singleton);
        Check<IConfigureOptions<JwtBearerOptions>, ConfigureJwtBearerOptions>(ServiceLifetime.Singleton);
        Check<IdentityMetrics, IdentityMetrics>(ServiceLifetime.Singleton);
        Assert.Contains(services, item => item.ServiceType == typeof(IConfigureOptions<HubOptions>));

        var workers = services.Where(item => item.ServiceType == typeof(IHostedService)
            && item.ImplementationType?.Assembly == typeof(IdentityModule).Assembly);
        Assert.Collection(workers,
            item => Assert.Equal(typeof(RolePermissionSyncHostedService), item.ImplementationType),
            item => Assert.Equal(typeof(SessionCleanupHostedService), item.ImplementationType));
        Assert.All(workers, item => Assert.Equal(ServiceLifetime.Singleton, item.Lifetime));
        CheckEvent<UserRegisteredIntegrationEvent, UserRegisteredEmailHandler>();
        CheckEvent<TokenGeneratedIntegrationEvent, TokenGeneratedLogHandler>();
        CheckEvent<FileStorageKeyChangedIntegrationEvent, FileStorageKeyChangedAvatarHandler>();

        using var root = services.BuildServiceProvider();
        var checks = root.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations;
        var database = Assert.Single(checks, item => item.Name == "db:identity");
        Assert.Equal(HealthStatus.Unhealthy, database.FailureStatus);

        void Check<TContract, TTarget>(ServiceLifetime expected) where TTarget : TContract
        {
            var descriptor = Assert.Single(services, item => !item.IsKeyedService &&
                item.ServiceType == typeof(TContract) && item.ImplementationType == typeof(TTarget));
            Assert.Equal(expected, descriptor.Lifetime);
        }

        void CheckEvent<TEvent, THandler>()
            where TEvent : IIntegrationEvent
            where THandler : IIntegrationEventHandler<TEvent>
        {
            Check<IIntegrationEventHandler<TEvent>, THandler>(ServiceLifetime.Scoped);
            Check<THandler, THandler>(ServiceLifetime.Scoped);
        }
    }

    [Theory]
    [InlineData(null, false, ServiceLifetime.Scoped)]
    [InlineData("s3", false, ServiceLifetime.Transient)]
    [InlineData("S3", true, ServiceLifetime.Scoped)]
    public void Storage_registration_observes_the_host_provider_and_quota_switch(string? provider, bool quota, ServiceLifetime expected)
    {
        using var config = Settings();
        config["Storage:Provider"] = provider;
        config["QuotaOptions:Enabled"] = quota.ToString();
        var storage = Assert.Single(Compose(config), item => item.ServiceType == typeof(IStorageService));
        Assert.Equal(expected, storage.Lifetime);
    }

    [Fact]
    public void Version_one_routes_preserve_their_verbs_anonymous_exceptions_and_rate_limits()
    {
        using var config = Settings();
        var services = Compose(config);
        services.AddLogging();
        services.AddRouting();
        services.AddApiVersioning();
        services.AddSingleton<IMediator>(_ => throw new InvalidOperationException("Unexpected dispatch."));
        services.AddSingleton(Substitute.For<IFrontendOriginResolver>());
        services.AddSingleton(Substitute.For<IDataProtectionProvider>());
        using var root = services.BuildServiceProvider();
        var routes = new Routes(root);
        new IdentityModule().MapEndpoints(routes);
        var mapped = routes.DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().ToArray();
        const string prefix = "api/v{version:apiVersion}/identity/";
        string[] expected =
        [
            "POST token/issue", "POST token/refresh", "POST self-register",
            "POST users/{id:guid}/resend-confirmation-email", "GET confirm-email",
            "POST forgot-password", "POST reset-password",
            "GET profile", "PUT profile/image", "POST change-password", "GET permissions",
            "POST 2fa/enroll", "POST 2fa/verify", "POST 2fa/disable",
            "PUT mobile-device", "POST mobile-session/logout", "GET sessions/me",
            "DELETE sessions/{sessionId:guid}", "POST sessions/revoke-all",
            "GET users/{userId:guid}/sessions", "GET sessions",
            "DELETE users/{userId:guid}/sessions/{sessionId:guid}", "POST users/{userId:guid}/sessions/revoke-all",
            "POST impersonation/start", "POST impersonation/end", "GET impersonation/grants",
            "POST impersonation/grants/{id:guid}/revoke", "GET users", "GET users/search", "GET users/{id:guid}",
            "POST register", "POST users/{id:guid}/confirm-email", "PUT profile", "PATCH users/{id:guid}",
            "DELETE users/{id:guid}", "GET users/{id:guid}/roles", "POST users/{id:guid}/roles",
            "GET users/{userId}/groups", "GET groups", "GET groups/{id:guid}", "POST groups",
            "PUT groups/{id:guid}", "DELETE groups/{id:guid}", "GET groups/{groupId:guid}/members",
            "POST groups/{groupId:guid}/members", "DELETE groups/{groupId:guid}/members/{userId}",
            "GET roles", "GET roles/{id:guid}", "POST roles", "DELETE roles/{id:guid}",
            "GET permissions/catalog", "GET {id:guid}/permissions", "PUT {id}/permissions"
        ];
        var operations = new List<string>();
        foreach (var endpoint in mapped)
        {
            var path = endpoint.RoutePattern.RawText?.TrimStart('/');
            Assert.NotNull(path);
            Assert.StartsWith(prefix, path, StringComparison.Ordinal);
            var relative = path[prefix.Length..];
            var metadata = endpoint.Metadata;
            var verb = Assert.Single(metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods);
            operations.Add($"{verb} {relative}");
            Assert.Contains("Identity", metadata.GetRequiredMetadata<ITagsMetadata>().Tags);
            var versions = metadata.GetRequiredMetadata<ApiVersionMetadata>();
            Assert.True(versions.IsMappedTo(new ApiVersion(1, 0)));
            Assert.False(versions.IsMappedTo(new ApiVersion(2, 0)));
            bool anonymous = relative is "token/issue" or "token/refresh" or "self-register"
                or "confirm-email" or "forgot-password" or "reset-password";
            bool limited = anonymous || relative is "users/{id:guid}/resend-confirmation-email" or "mobile-device";
            Assert.Equal(anonymous, metadata.GetMetadata<IAllowAnonymous>() is not null);
            Assert.Equal(limited ? "auth" : null, metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName);
            if (relative == "users/{id:guid}/resend-confirmation-email")
            {
                var permission = metadata.GetRequiredMetadata<IRequiredPermissionMetadata>();
                Assert.Equal(IdentityPermissions.Users.ConfirmEmail, Assert.Single(permission.RequiredPermissions));
            }
            if (relative == "mobile-device")
            {
                Assert.NotNull(metadata.GetMetadata<IAuthorizeData>());
            }
        }
        Assert.Equal(expected, operations);
    }

    private sealed class Routes(IServiceProvider provider) : IEndpointRouteBuilder
    {
        public IServiceProvider ServiceProvider => provider;
        public ICollection<EndpointDataSource> DataSources { get; } = [];
        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(provider);
    }

    private static ClaimsPrincipal Principal(Guid id, string tenant) => new(new ClaimsIdentity(
        [new Claim(ClaimTypes.NameIdentifier, id.ToString()), new Claim("tenant", tenant)], "test"));

    private static ConfigurationManager Settings() => new()
    {
        ["JwtOptions:Issuer"] = "issuer.invalid",
        ["JwtOptions:Audience"] = "audience.invalid",
        ["JwtOptions:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
    };

    private static IServiceCollection Compose(ConfigurationManager config, Action<IServiceCollection>? before = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        before?.Invoke(services);
        var builder = Substitute.For<IHostApplicationBuilder>();
        builder.Configuration.Returns(config);
        builder.Services.Returns(services);
        new IdentityModule().ConfigureServices(builder);
        return services;
    }

    // Supply the host's collaborators only after module registration. No store is opened, seeded or queried.
    private static ServiceProvider OfflineProvider(IServiceCollection services)
    {
        services.AddLogging();
        services.AddMetrics();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(Substitute.For<IHostEnvironment>());
        services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        services.AddSingleton(new DbContextOptionsBuilder<IdentityDbContext>().UseSqlite("Data Source=:memory:").Options);
        services.AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(
            new StaticMultiTenantContextAccessor<AppTenantInfo>(new AppTenantInfo("acme", "acme") { IsActive = true }));
        services.AddSingleton(Substitute.For<IStorageService>());
        services.AddSingleton(Substitute.For<IJobService>());
        services.AddSingleton(Substitute.For<IMailService>());
        services.AddSingleton(Substitute.For<IOutboxStore>());
        services.AddSingleton(Substitute.For<IAuditClient>());
        services.AddSingleton(Substitute.For<HybridCache>());
        services.AddSingleton(Substitute.For<IStringLocalizer<IdentityResources>>());
        services.AddSingleton(Substitute.For<IHttpClientFactory>());
        services.AddSingleton(Substitute.For<IReportDirectoryScope>());
        return services.BuildServiceProvider(validateScopes: true);
    }
}
