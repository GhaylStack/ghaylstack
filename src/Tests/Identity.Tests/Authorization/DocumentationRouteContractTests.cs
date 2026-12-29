using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Modules.Identity.Authorization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace GhaylStack.Modules.Identity.Tests.Authorization;

public sealed class DocumentationRouteContractTests
{
    private static readonly AuthorizationPolicy Policy = new AuthorizationPolicyBuilder("Bearer")
        .RequireAuthenticatedUser()
        .RequireRequiredPermissions()
        .Build();

    [Theory]
    [InlineData("/sCaLaR/v1")]
    [InlineData("/openapi/v1.json")]
    [InlineData("/favicon.ico")]
    public async Task PublicDocumentationRunsExactlyOnce(string path)
    {
        var http = new DefaultHttpContext();
        http.Request.Path = path;
        http.SetEndpoint(new Endpoint(null, EndpointMetadataCollection.Empty, "Public documentation"));
        var calls = 0;

        await new PathAwareAuthorizationHandler().HandleAsync(
            _ => { calls++; return Task.CompletedTask; }, http, Policy, PolicyAuthorizationResult.Challenge());

        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task UnmappedDocumentationReturnsNotFound()
    {
        using var body = new MemoryStream();
        var http = new DefaultHttpContext();
        http.Request.Path = "/openapi/missing.json";
        http.Response.Body = body;
        await new PathAwareAuthorizationHandler().HandleAsync(
            Unexpected, http, Policy, PolicyAuthorizationResult.Challenge());

        Assert.Equal(404, http.Response.StatusCode);
        Assert.Equal("Endpoint not found.", System.Text.Encoding.UTF8.GetString(body.ToArray()));
    }

    [Theory]
    [InlineData("/scalar/private", "policy")]
    [InlineData("/openapi/internal", "authorize")]
    [InlineData("/favicon.ico/admin", "permission")]
    [InlineData("/scalarish", null)]
    [InlineData("/openapi-admin", null)]
    [InlineData("/favicon.ico2", null)]
    [InlineData("/api/tenants", null)]
    public async Task ExplicitProtectionAndLookalikesUseStandardMiddleware(string path, string? protection)
    {
        var authentication = Substitute.For<IAuthenticationService>();
        using var services = new ServiceCollection().AddSingleton(authentication).BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };
        http.Request.Path = path;
        object[] entries = protection switch
        {
            "policy" => [Policy],
            "authorize" => [new AuthorizeAttribute()],
            "permission" => [new RequiredPermissionAttribute("Permissions.Invoices.Read")],
            _ => []
        };
        http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(entries), "Synthetic route"));
        var handler = new PathAwareAuthorizationHandler();

        await handler.HandleAsync(Unexpected, http, Policy, PolicyAuthorizationResult.Challenge());
        await authentication.Received(1).ChallengeAsync(http, "Bearer", null);
        await handler.HandleAsync(Unexpected, http, Policy, PolicyAuthorizationResult.Forbid());
        await authentication.Received(1).ForbidAsync(http, "Bearer", null);

        var calls = 0;
        await handler.HandleAsync(
            _ => { calls++; return Task.CompletedTask; }, http, Policy, PolicyAuthorizationResult.Success());
        Assert.Equal(1, calls);
    }

    private static Task Unexpected(HttpContext context) => throw new InvalidOperationException(context.Request.Path);
}
