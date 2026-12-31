using System.Security.Claims;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Modules.Identity.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using static GhaylStack.Modules.Identity.Tests.Authorization.PermissionReadScope;

namespace GhaylStack.Modules.Identity.Tests.Authorization;

public sealed class PermissionReadBoundaryTests
{
    [Theory]
    [InlineData("sub", "Reviewer")]
    [InlineData("sub", " ")]
    [InlineData(ClaimTypes.NameIdentifier, "different")]
    [InlineData(ClaimTypes.NameIdentifier, "")]
    public async Task Inconsistent_subject_aliases_are_rejected_before_reading_grants(string claim, string value)
    {
        await using var scope = new PermissionReadScope();
        await scope.GrantAsync();
        var policy = scope.Services.GetRequiredService<IAuthorizationService>();
        scope.Http.SetEndpoint(new Endpoint(null,
            new EndpointMetadataCollection(new RequiredPermissionAttribute(Read)), "Read documents"));
        var identity = Assert.IsType<ClaimsIdentity>(scope.Http.User.Identity);
        var conflict = new Claim(claim, value);
        identity.AddClaim(conflict);

        var rejection = await policy.AuthorizeAsync(scope.Http.User, scope.Http, RequiredPermissionDefaults.PolicyName);
        Assert.False(rejection.Succeeded);
        Assert.NotNull(rejection.Failure);
        Assert.Single(rejection.Failure.FailedRequirements.OfType<PermissionAuthorizationRequirement>());
        await Assert.ThrowsAsync<UnauthorizedException>(() => scope.Permissions.HasPermissionAsync(Subject, Read, Token));
        await Assert.ThrowsAsync<UnauthorizedException>(() => scope.Permissions.GetPermissionsAsync(Subject, Token));
        Assert.Empty(scope.Rows);

        identity.RemoveClaim(Assert.Single(identity.Claims, c => c.Type == claim && c.Value == value));
        Assert.True((await policy.AuthorizeAsync(scope.Http.User, scope.Http, RequiredPermissionDefaults.PolicyName)).Succeeded);
        Assert.True(Assert.Single(scope.Rows));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\u2003")]
    public async Task An_empty_key_cannot_be_granted_and_does_not_hide_cancellation(string? key)
    {
        await using var scope = new PermissionReadScope();
        await scope.GrantAsync();
        Assert.False(await scope.Permissions.HasPermissionAsync(Subject, key!, Token));
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await stop.CancelAsync();
        var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scope.Permissions.HasPermissionAsync(Subject, key!, stop.Token));
        Assert.Equal(stop.Token, cancelled.CancellationToken);
        Assert.Empty(scope.Rows);
        Assert.True(await scope.Permissions.HasPermissionAsync(Subject, Read, Token));
    }

    [Fact]
    public async Task A_context_bound_to_another_tenant_is_refused_before_any_query()
    {
        await using var scope = new PermissionReadScope(store: "south");
        await scope.GrantAsync();
        Assert.Equal("south", scope.Database.TenantInfo?.Id);
        await Assert.ThrowsAsync<UnauthorizedException>(() => scope.Permissions.GetPermissionsAsync(Subject, Token));
        await Assert.ThrowsAsync<UnauthorizedException>(() => scope.Permissions.HasPermissionAsync(Subject, Read, Token));
        Assert.Empty(scope.Rows);
    }

    [Fact]
    public async Task A_case_insensitive_database_match_must_still_identify_the_exact_subject()
    {
        await using var scope = new PermissionReadScope(foldSubject: true);
        await scope.GrantAsync();
        const string variant = "Reviewer";
        scope.Http.User = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, variant),
            new Claim(ClaimConstants.Tenant, Tenant)
        ], "Bearer"));

        await Assert.ThrowsAsync<UnauthorizedException>(() => scope.Permissions.GetPermissionsAsync(variant, Token));
        await Assert.ThrowsAsync<UnauthorizedException>(() => scope.Permissions.HasPermissionAsync(variant, Read, Token));
        // A missing row would also deny. Require the database to have returned a row on both reads.
        Assert.Equal([true, true], scope.Rows);
        scope.Http.User = Principal(Subject, Tenant);
        Assert.True(await scope.Permissions.HasPermissionAsync(Subject, Read, Token));
        Assert.Equal([Read], await scope.Permissions.GetPermissionsAsync(Subject, Token));
    }
}
