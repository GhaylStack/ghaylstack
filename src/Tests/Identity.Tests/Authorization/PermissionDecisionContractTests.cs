using System.Security.Claims;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Modules.Identity.Authorization;
using GhaylStack.Modules.Identity.Contracts.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace GhaylStack.Modules.Identity.Tests.Authorization;

public sealed class PermissionDecisionContractTests
{
    private const string First = "Permissions.Documents.Folder.View";
    private const string Second = "Permissions.Documents.Folder.Sign";
    private const string Subject = "a2732bbe-2c93-414b-9601-d703650b3351";

    [Fact]
    public void DeclarationsPreserveArgumentsButCaptureTheirOwnSet()
    {
        string[] more = [First, First.ToUpperInvariant(), " ", " untouched "];
        var metadata = new RequiredPermissionAttribute(null, more);
        more[0] = Second;

        Assert.Null(metadata.RequiredPermission);
        Assert.Same(more, metadata.AdditionalRequiredPermissions);
        Assert.Equal(2, metadata.RequiredPermissions.Count);
        Assert.True(metadata.RequiredPermissions.SetEquals([First.ToUpperInvariant(), " untouched "]));
        Assert.Empty(new RequiredPermissionAttribute(" ", null).RequiredPermissions);
    }

    [Fact]
    public async Task EveryConventionContributesToTheDecision()
    {
        var route = new RouteConvention();
        Assert.Same(route, route.RequirePermission(First));
        Assert.Same(route, route.RequirePermission(First.ToUpperInvariant(), Second));

        var users = Substitute.For<IUserService>();
        users.GetPermissionsAsync(Subject, CancellationToken.None).Returns(new List<string> { First });
        var endpoint = route.Build();

        Assert.Equal(2, endpoint.Metadata.GetOrderedMetadata<IRequiredPermissionMetadata>().Count);
        var denied = await EvaluateAsync(users, endpoint);
        Assert.False(denied.HasSucceeded);
        await users.Received(1).GetPermissionsAsync(Subject, CancellationToken.None);
        Assert.Single(users.ReceivedCalls());

        users.GetPermissionsAsync(Subject, CancellationToken.None).Returns(new List<string> { Second, First });
        Assert.True((await EvaluateAsync(users, endpoint)).HasSucceeded);
        await users.Received(2).GetPermissionsAsync(Subject, CancellationToken.None);
        Assert.Equal(2, users.ReceivedCalls().Count());
    }

    [Fact]
    public async Task IndependentPositiveLookupsCannotCombineIncompatibleSnapshots()
    {
        var users = Substitute.For<IUserService>();
        users.HasPermissionAsync(Subject, Arg.Any<string>(), CancellationToken.None).Returns(true);
        var snapshots = new Queue<List<string>?>([null, [], [First], [Second], [First, First],
            [First, Second.ToUpperInvariant()], [First, Second, " "], [First, Second]]);
        users.GetPermissionsAsync(Subject, CancellationToken.None)
            .Returns(_ => Task.FromResult(snapshots.Dequeue()));

        var endpoint = Route(new RequiredPermissionAttribute(First, Second));
        for (int i = 0; i < 7; i++)
        {
            Assert.False((await EvaluateAsync(users, endpoint)).HasSucceeded);
        }

        Assert.True((await EvaluateAsync(users, endpoint)).HasSucceeded);
        await users.Received(8).GetPermissionsAsync(Subject, CancellationToken.None);
        Assert.Equal(8, users.ReceivedCalls().Count());
    }

    [Fact]
    public async Task AnAbortedSnapshotCannotAuthorizeAfterTheLookup()
    {
        using var abort = new CancellationTokenSource();
        var users = Substitute.For<IUserService>();
        var http = new DefaultHttpContext { RequestAborted = abort.Token };
        http.SetEndpoint(Route(new RequiredPermissionAttribute(First, Second)));
        users.GetPermissionsAsync(Subject, abort.Token).Returns(async Task<List<string>?> (_) =>
        {
            await abort.CancelAsync();
            return new List<string> { First, Second };
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => EvaluateAsync(users, http));
        await users.Received(1).GetPermissionsAsync(Subject, abort.Token);
        Assert.Single(users.ReceivedCalls());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnEmptyDeclarationCannotBeOverriddenByAValidOne(bool emptyFirst)
    {
        var valid = new RequiredPermissionAttribute(First);
        var empty = new RequiredPermissionAttribute(null, " ");
        var endpoint = emptyFirst ? Route(empty, valid) : Route(valid, empty);
        var users = Substitute.For<IUserService>();
        users.HasPermissionAsync(Subject, First, CancellationToken.None).Returns(true);

        Assert.False((await EvaluateAsync(users, endpoint)).HasSucceeded);
        Assert.Empty(users.ReceivedCalls());
    }

    [Fact]
    public async Task MalformedMetadataCannotContributeAnEmptyOrBlankGrant()
    {
        var users = Substitute.For<IUserService>();
        var declaration = Substitute.For<IRequiredPermissionMetadata>();
        declaration.RequiredPermissions.Returns(new HashSet<string>(StringComparer.Ordinal) { First, " " });
        Assert.False((await EvaluateAsync(users, Route(declaration))).HasSucceeded);
        declaration.RequiredPermissions.Returns((HashSet<string>)null!);
        Assert.False((await EvaluateAsync(users, Route(declaration))).HasSucceeded);
        Assert.Empty(users.ReceivedCalls());
    }

    [Fact]
    public async Task MissingMetadataOnlyCompletesThePermissionRequirement()
    {
        var users = Substitute.For<IUserService>();
        var independent = new DenyAnonymousAuthorizationRequirement();
        var decision = new AuthorizationHandlerContext(
            [new PermissionAuthorizationRequirement(), independent], new ClaimsPrincipal(), Route());

        await new RequiredPermissionAuthorizationHandler(users).HandleAsync(decision);

        Assert.Same(independent, Assert.Single(decision.PendingRequirements));
        Assert.False(decision.HasSucceeded);
        Assert.Empty(users.ReceivedCalls());
    }

    [Theory]
    [InlineData(null, "Bearer")]
    [InlineData(" ", "Bearer")]
    [InlineData(Subject, null)]
    public async Task UnauthenticatedOrMissingSubjectsNeverGrant(string? id, string? authenticationType)
    {
        var users = Substitute.For<IUserService>();
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
            id is null ? [] : [new Claim(ClaimTypes.NameIdentifier, id)], authenticationType));

        var result = await EvaluateAsync(users, Route(new RequiredPermissionAttribute(First)), principal);
        Assert.False(result.HasSucceeded);
        Assert.Empty(users.ReceivedCalls());
    }

    [Fact]
    public async Task AClaimCannotReplaceARejectedServerLookup()
    {
        var users = Substitute.For<IUserService>();
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, Subject), new Claim("permission", First), new Claim(ClaimTypes.Role, "Admin")],
            "Bearer");

        var decision = await EvaluateAsync(users,
            Route(new RequiredPermissionAttribute(First, Second)), new ClaimsPrincipal(identity));

        Assert.False(decision.HasSucceeded);
        await users.Received(1).GetPermissionsAsync(Subject, CancellationToken.None);
        Assert.Single(users.ReceivedCalls());
    }

    [Fact]
    public async Task RequestAbortAndLookupFailuresPropagate()
    {
        using var abort = new CancellationTokenSource();
        var users = Substitute.For<IUserService>();
        var http = new DefaultHttpContext { RequestAborted = abort.Token };
        http.SetEndpoint(Route(new RequiredPermissionAttribute(First)));
        users.HasPermissionAsync(Subject, First, abort.Token).Returns(Task.FromException<bool>(new InvalidOperationException()));

        await Assert.ThrowsAsync<InvalidOperationException>(() => EvaluateAsync(users, http));
        await users.Received(1).HasPermissionAsync(Subject, First, abort.Token);
        await abort.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => EvaluateAsync(users, http));
    }

    [Fact]
    public async Task RepeatedRegistrationKeepsOneScopedHandlerAndAnAuthenticatedBearerPolicy()
    {
        var services = new ServiceCollection();
        var other = Substitute.For<IAuthorizationHandler>();
        services.AddSingleton(other);
        var builder = services.AddAuthorizationBuilder();
        Assert.Same(builder, builder.AddRequiredPermissionPolicy().AddRequiredPermissionPolicy());
        var binding = Assert.Single(services, d => d.ImplementationType == typeof(RequiredPermissionAuthorizationHandler));
        Assert.Equal(typeof(IAuthorizationHandler), binding.ServiceType);
        Assert.Equal(ServiceLifetime.Scoped, binding.Lifetime);
        Assert.Contains(services, d => d.ImplementationInstance == other);

        using var provider = services.BuildServiceProvider();
        var resolver = provider.GetRequiredService<IAuthorizationPolicyProvider>();
        var policy = await resolver.GetPolicyAsync(RequiredPermissionDefaults.PolicyName);
        Assert.NotNull(policy);
        Assert.Equal("Bearer", Assert.Single(policy.AuthenticationSchemes));
        Assert.Single(policy.Requirements.OfType<DenyAnonymousAuthorizationRequirement>());
        Assert.Single(policy.Requirements.OfType<PermissionAuthorizationRequirement>());
    }

    private static Endpoint Route(params object[] metadata) =>
        new(null, new EndpointMetadataCollection(metadata), "Synthetic route");

    private static async Task<AuthorizationHandlerContext> EvaluateAsync(
        IUserService users,
        object resource,
        ClaimsPrincipal? principal = null)
    {
        principal ??= new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, Subject)], "Bearer"));
        var context = new AuthorizationHandlerContext([new PermissionAuthorizationRequirement()], principal, resource);
        await new RequiredPermissionAuthorizationHandler(users).HandleAsync(context).ConfigureAwait(false);
        return context;
    }

    private sealed class RouteConvention : IEndpointConventionBuilder
    {
        private readonly RouteEndpointBuilder _route = new(
            static _ => Task.CompletedTask, RoutePatternFactory.Parse("/documents"), 0);

        public void Add(Action<EndpointBuilder> convention) => convention(_route);
        public Endpoint Build() => _route.Build();
    }
}
