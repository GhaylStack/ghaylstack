using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Web.FeatureFlags;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.FeatureManagement;

namespace GhaylStack.Framework.Tests.Acceptance;

public sealed class TenantFeatureRegistrationTests
{
    private const string Feature = "BranchPreview";

    [Fact]
    public async Task Without_a_tenant_provider_the_registered_alias_uses_only_anonymous_discovery()
    {
        using var settings = Settings();
        var registrations = new ServiceCollection().AddLogging().AddSingleton<IConfiguration>(settings);
        Assert.Same(registrations, registrations.AddGhaylFeatureFlags(settings));
        await using var root = registrations.BuildServiceProvider(validateScopes: true);
        await using var scope = root.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var features = services.GetRequiredService<IFeatureManager>();
        var ambient = services.GetRequiredService<IHttpContextAccessor>();
        Assert.False(await features.IsEnabledAsync(Feature));

        var http = new DefaultHttpContext { RequestServices = services };
        http.Request.Method = HttpMethods.Get;
        http.Request.Headers[MultitenancyConstants.Identifier] = "north";
        http.SetEndpoint(new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse("/tenants/list"),
            0, new EndpointMetadataCollection(new AllowAnonymousAttribute()), "discovery"));
        ambient.HttpContext = http;
        try
        {
            Assert.True(await features.IsEnabledAsync(Feature));
            http.User = Signed("north");
            Assert.False(await features.IsEnabledAsync(Feature));
        }
        finally
        {
            ambient.HttpContext = null;
        }

        Assert.False(await features.IsEnabledAsync(Feature));
    }

    [Fact]
    public async Task Overlapping_scopes_get_their_own_decision_from_one_configured_pipeline()
    {
        using var settings = Settings();
        var registrations = new ServiceCollection().AddLogging().AddSingleton<IConfiguration>(settings);
        registrations.AddMultiTenant<AppTenantInfo>().WithInMemoryStore();
        registrations.AddGhaylFeatureFlags(settings);
        await using var root = registrations.BuildServiceProvider(validateScopes: true);

        await using (var scope = root.CreateAsyncScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
            Assert.True(await store.AddAsync(new AppTenantInfo("north", "coast") { IsActive = true }));
            Assert.True(await store.AddAsync(new AppTenantInfo("south", "inland") { IsActive = true }));
        }

        // All four requests have separate service scopes and are suspended together before evaluation.
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = 0;
        var executions = 0;
        var token = TestContext.Current.CancellationToken;
        var app = new ApplicationBuilder(root);
        var gate = new FeatureGateEndpointFilter(Feature);
        app.Run(async http =>
        {
            var services = http.RequestServices;
            var store = services.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
            var tenant = await store.GetByIdentifierAsync(http.TraceIdentifier);
            services.GetRequiredService<IMultiTenantContextSetter>().MultiTenantContext =
                new MultiTenantContext<AppTenantInfo>(tenant);

            if (Interlocked.Increment(ref waiting) == 4)
            {
                arrived.TrySetResult();
            }

            await arrived.Task.WaitAsync(TimeSpan.FromSeconds(15), token);
            var decision = await gate.InvokeAsync(EndpointFilterInvocationContext.Create(http), context =>
            {
                Assert.Same(http, context.HttpContext);
                Interlocked.Increment(ref executions);
                return ValueTask.FromResult<object?>(TypedResults.NoContent());
            });
            await Assert.IsAssignableFrom<IResult>(decision).ExecuteAsync(http);
        });
        var pipeline = app.Build();

        await Task.WhenAll(
            SendAsync("coast", "north", StatusCodes.Status204NoContent),
            SendAsync("inland", "south", StatusCodes.Status404NotFound),
            SendAsync("coast", "south", StatusCodes.Status404NotFound),
            SendAsync("unknown", "north", StatusCodes.Status404NotFound));
        Assert.Equal(4, waiting);
        Assert.Equal(1, executions);
        Assert.Null(root.GetRequiredService<IHttpContextAccessor>().HttpContext);

        async Task SendAsync(string selector, string claim, int expected)
        {
            await using var scope = root.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var http = new DefaultHttpContext
            {
                RequestServices = services,
                TraceIdentifier = selector,
                User = Signed(claim)
            };
            http.Request.Headers[MultitenancyConstants.Identifier] = claim == "north" ? "south" : "north";
            var ambient = services.GetRequiredService<IHttpContextAccessor>();
            ambient.HttpContext = http;
            try
            {
                await pipeline(http);
                Assert.Same(http, ambient.HttpContext);
                Assert.Equal(expected, http.Response.StatusCode);
            }
            finally
            {
                ambient.HttpContext = null;
            }
        }
    }

    private static ClaimsPrincipal Signed(string id) =>
        new(new ClaimsIdentity([new Claim(ClaimConstants.Tenant, id)], "local"));

    private static ConfigurationManager Settings() => new()
    {
        ["FeatureManagement:BranchPreview:EnabledFor:0:Name"] = "Tenant",
        ["FeatureManagement:BranchPreview:EnabledFor:0:Parameters:AllowedTenants:0"] = "NORTH"
    };
}
