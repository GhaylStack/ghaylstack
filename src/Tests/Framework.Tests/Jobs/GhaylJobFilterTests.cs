using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Jobs;
using GhaylStack.Framework.Shared.Multitenancy;
using Hangfire;
using Hangfire.Client;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Framework.Tests.Jobs;

public sealed class GhaylJobFilterTests
{
    [Fact]
    public void Authenticated_request_replaces_reserved_values_with_only_request_ids()
    {
        using var request = RequestTenant("acme");
        using var root = Services(request, "acme", authenticated: true);
        var filter = new GhaylJobFilter(root);
        var context = WithExistingParameters();

        filter.OnCreating(context);
        filter.OnCreated(new CreatedContext(context,
            new BackgroundJob(JobContexts.Id, context.Job, DateTime.UtcNow), false, null));

        context.Parameters.Count.ShouldBe(3);
        context.Parameters["tenant"].ShouldBe("acme");
        context.Parameters["userId"].ShouldBe("operator-7");
        context.Parameters["correlation"].ShouldBe("batch-5");
    }

    [Theory]
    [InlineData("ACME")]
    [InlineData("globex")]
    [InlineData(null)]
    public void Authenticated_claim_requires_an_exact_resolved_tenant(string? resolvedTenant)
    {
        using var request = RequestTenant(resolvedTenant);
        using var root = Services(request, "acme", authenticated: true);
        var context = JobContexts.Creating();

        var failure = Should.Throw<InvalidOperationException>(() => new GhaylJobFilter(root).OnCreating(context));

        failure.Message.ShouldNotContain("acme");
        context.Parameters.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("acme")]
    public void Anonymous_request_discards_claims_and_stale_actor(string? tenant)
    {
        using var request = RequestTenant(tenant);
        using var root = Services(request, "globex", authenticated: false);
        var context = WithExistingParameters();

        new GhaylJobFilter(root).OnCreating(context);

        context.Parameters.ContainsKey("userId").ShouldBeFalse();
        context.Parameters.TryGetValue("tenant", out var stored).ShouldBe(tenant is not null);
        stored.ShouldBe(tenant);
        context.Parameters["correlation"].ShouldBe("batch-5");
    }

    [Fact]
    public void Non_http_producers_keep_their_explicit_parameters()
    {
        using var root = new ServiceCollection().BuildServiceProvider();
        var context = WithExistingParameters();

        new GhaylJobFilter(root).OnCreating(context);

        context.Parameters["tenant"].ShouldBe("explicit-tenant");
        context.Parameters["userId"].ShouldBe("explicit-actor");
    }

    private static CreatingContext WithExistingParameters()
    {
        var context = JobContexts.Creating();
        context.SetJobParameter("tenant", "explicit-tenant");
        context.SetJobParameter("userId", "explicit-actor");
        context.SetJobParameter("correlation", "batch-5");
        return context;
    }

    private static ServiceProvider RequestTenant(string? id)
    {
        var services = new ServiceCollection();
        if (id is not null)
        {
            var tenant = new AppTenantInfo(id, "public-alias") { AdminEmail = "private@example.invalid" };
            services.AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(
                new StaticMultiTenantContextAccessor<AppTenantInfo>(tenant));
        }

        return services.BuildServiceProvider();
    }

    private static ServiceProvider Services(IServiceProvider request, string claim, bool authenticated)
    {
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(new DefaultHttpContext
        {
            RequestServices = request,
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("tenant", claim), new Claim(ClaimTypes.NameIdentifier, "operator-7")],
                authenticated ? "tests" : null))
        });

        return new ServiceCollection().AddSingleton(accessor).BuildServiceProvider();
    }
}
