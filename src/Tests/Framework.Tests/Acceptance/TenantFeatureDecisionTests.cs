using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Web.FeatureFlags;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.Configuration;
using Microsoft.FeatureManagement;

namespace GhaylStack.Framework.Tests.Acceptance;

public sealed class TenantFeatureDecisionTests
{
    private const string Discovery = "/api/v1/tenants/{slug}";
    private const string Selected = "north";

    [Fact]
    public void Missing_evaluation_is_rejected_before_looking_for_a_request()
    {
        var filter = new TenantFeatureFilter(new HttpContextAccessor());
        Assert.Throws<ArgumentNullException>("context", () => { _ = filter.EvaluateAsync(null!); });
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("  ", false)]
    [InlineData("north", true)]
    [InlineData("NORTH", true)]
    [InlineData("north ", false)]
    [InlineData("south", false)]
    public async Task Background_work_uses_the_resolved_id_and_the_configured_list(string? id, bool enabled)
    {
        Assert.Equal(enabled, await DecideAsync(id, null));
    }

    [Theory]
    [InlineData("one", "north", true)]
    [InlineData("one", "NORTH", false)]
    [InlineData("one", null, false)]
    [InlineData("none", "north", false)]
    [InlineData("repeated", "north", false)]
    [InlineData("split", "north", false)]
    [InlineData("conflicting", "north", false)]
    [InlineData("untrusted-only", "north", false)]
    [InlineData("untrusted-extra", "north", true)]
    [InlineData("other-first", "north", true)]
    [InlineData("another-empty", "north", true)]
    [InlineData("alias", "north", false)]
    public async Task Only_authenticated_identities_count_and_exactly_one_claim_must_match(
        string shape, string? id, bool enabled)
    {
        static ClaimsIdentity User(params string[] tenants) =>
            new(tenants.Select(value => new Claim(ClaimConstants.Tenant, value)), "test");
        static ClaimsIdentity Unsigned(string value) => new([new Claim(ClaimConstants.Tenant, value)]);

        ClaimsIdentity[] identities = shape switch
        {
            "one" => [User(Selected)],
            "none" => [User()],
            "repeated" => [User(Selected, Selected)],
            "split" => [User(Selected), User(Selected)],
            "conflicting" => [User(Selected), User("south")],
            "untrusted-only" => [Unsigned(Selected), User()],
            "untrusted-extra" => [User(Selected), Unsigned("south")],
            "other-first" => [Unsigned("south"), User(Selected)],
            "another-empty" => [User(), User(Selected)],
            "alias" => [User("slug")],
            _ => throw new ArgumentOutOfRangeException(nameof(shape))
        };
        var http = Request(Discovery, true);
        http.User = new ClaimsPrincipal(identities);
        http.Request.Headers[MultitenancyConstants.Identifier] = Selected;
        Assert.Equal(enabled, await DecideAsync(id, http));
    }

    [Theory]
    [InlineData("GET", "/api/TeNaNtS/info", true, true)]
    [InlineData("GET", "/tenants", true, true)]
    [InlineData("POST", "/tenants", true, false)]
    [InlineData("HEAD", "/tenants", true, false)]
    [InlineData("GET", "/tenants", false, false)]
    [InlineData("GET", "/all-tenants", true, false)]
    [InlineData("GET", "/api/{tenants}", true, false)]
    [InlineData("GET", "/tenants-{value}", true, false)]
    [InlineData("GET", "/api/tenantstatus", true, false)]
    public async Task Discovery_checks_the_matched_route_and_metadata_instead_of_the_raw_path(
        string method, string template, bool anonymous, bool enabled)
    {
        var http = Request(template, anonymous);
        http.Request.Method = method;
        http.Request.Path = "/api/tenants/info";
        http.Request.Headers[MultitenancyConstants.Identifier] = "NORTH";
        Assert.Equal(enabled, await DecideAsync(null, http));
    }

    [Fact]
    public async Task Missing_endpoint_and_non_route_endpoint_reject_a_discovery_hint()
    {
        var http = Request(null, true);
        http.Request.Headers[MultitenancyConstants.Identifier] = Selected;
        Assert.False(await DecideAsync(null, http));
        http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new AllowAnonymousAttribute()), "tenants"));
        Assert.False(await DecideAsync(null, http));
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(null, "", false)]
    [InlineData(null, "north ", false)]
    [InlineData(null, "north,south", false)]
    [InlineData(null, "north", true)]
    [InlineData("  ", "north", true)]
    [InlineData("south", "north", false)]
    [InlineData("north", "south", true)]
    public async Task A_single_hint_can_only_supply_an_absent_anonymous_scope(
        string? id, string? hint, bool enabled)
    {
        var http = Request(Discovery, true);
        if (hint is not null)
        {
            http.Request.Headers[MultitenancyConstants.Identifier] = hint;
        }

        Assert.Equal(enabled, await DecideAsync(id, http));
    }

    [Theory]
    [InlineData("north")]
    [InlineData("south")]
    public async Task Two_header_values_cannot_supply_the_scope_even_if_identical(string second)
    {
        var http = Request(Discovery, true);
        http.Request.Headers.Append(MultitenancyConstants.Identifier, Selected);
        http.Request.Headers.Append(MultitenancyConstants.Identifier, second);
        Assert.False(await DecideAsync(null, http));
        Assert.True(await DecideAsync(Selected, http));
    }

    [Fact]
    public async Task Absent_or_scalar_parameters_fail_closed_and_each_evaluation_reads_its_own_options()
    {
        var filter = new TenantFeatureFilter(new RequestAccessor(null), Scope(Selected));
        Assert.False(await filter.EvaluateAsync(new FeatureFilterEvaluationContext
        {
            FeatureName = "Preview", Parameters = null!
        }));
        using var settings = new ConfigurationManager();
        var input = new FeatureFilterEvaluationContext { FeatureName = "Preview", Parameters = settings };
        Assert.False(await filter.EvaluateAsync(input));
        settings["AllowedTenants"] = Selected;
        Assert.False(await filter.EvaluateAsync(input));
        settings["AllowedTenants:0"] = "NORTH";
        Assert.True(await filter.EvaluateAsync(input));
        settings["AllowedTenants:0"] = "south";
        Assert.False(await filter.EvaluateAsync(input));
    }

    private static DefaultHttpContext Request(string? template, bool anonymous)
    {
        var http = new DefaultHttpContext();
        http.Request.Method = HttpMethods.Get;
        if (template is not null)
        {
            var metadata = anonymous
                ? new EndpointMetadataCollection(new AllowAnonymousAttribute())
                : EndpointMetadataCollection.Empty;
            http.SetEndpoint(new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse(template),
                0, metadata, template));
        }

        return http;
    }

    private static StaticMultiTenantContextAccessor<AppTenantInfo> Scope(string id) =>
        new(new AppTenantInfo(id, "slug"));

    private static async Task<bool> DecideAsync(string? id, HttpContext? http)
    {
        using var settings = new ConfigurationManager
        {
            ["AllowedTenants:0"] = "east",
            ["AllowedTenants:1"] = "North"
        };
        var filter = new TenantFeatureFilter(new RequestAccessor(http), id is null ? null : Scope(id));
        return await filter.EvaluateAsync(new FeatureFilterEvaluationContext
        {
            FeatureName = "Preview",
            Parameters = settings
        });
    }

    private sealed class RequestAccessor(HttpContext? current) : IHttpContextAccessor
    {
        public HttpContext? HttpContext { get; set; } = current;
    }
}
