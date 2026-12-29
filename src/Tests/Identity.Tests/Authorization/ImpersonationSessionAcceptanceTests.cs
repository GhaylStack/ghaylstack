using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Finbuckle.MultiTenant.Extensions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Identity.Tests.Authorization;

public sealed class ImpersonationSessionAcceptanceTests : IAsyncLifetime
{
    private readonly IdentityAcceptanceStore _store = new();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly string _actor = Guid.NewGuid().ToString();
    private readonly string _member = Guid.NewGuid().ToString();

    public ValueTask InitializeAsync() => _store.InitializeAsync();
    public ValueTask DisposeAsync() => _store.DisposeAsync();

    [Theory]
    [InlineData(JwtRegisteredClaimNames.Jti, null)]
    [InlineData(JwtRegisteredClaimNames.Jti, "")]
    [InlineData(JwtRegisteredClaimNames.Jti, "  ")]
    [InlineData(ClaimConstants.ActorSubject, null)]
    [InlineData(ClaimConstants.ActorSubject, "")]
    [InlineData(ClaimConstants.ActorSubject, "  ")]
    [InlineData(ClaimConstants.ActorTenant, null)]
    [InlineData(ClaimConstants.ActorTenant, "")]
    [InlineData(ClaimConstants.ActorTenant, "  ")]
    public async Task IncompleteImpersonationClaimsAreDeniedEvenWithAnActiveGrant(string type, string? replacement)
    {
        await using var node = CreateNode();
        var active = await IssueAsync(node);
        var identity = Principal(active).Identities.Single();
        identity.RemoveClaim(identity.FindFirst(type)!);
        if (replacement is not null)
        {
            identity.AddClaim(new Claim(type, replacement));
        }

        Assert.False(await SessionAccess.IsAllowedAsync(new ClaimsPrincipal(identity), node, _ct));
    }

    [Theory]
    [InlineData(JwtRegisteredClaimNames.Jti)]
    [InlineData(ClaimConstants.ActorSubject)]
    [InlineData(ClaimConstants.ActorTenant)]
    [InlineData(ClaimConstants.SessionId)]
    public async Task AmbiguousImpersonationOrMixedSessionBindingIsDenied(string type)
    {
        await using var node = CreateNode();
        var active = await IssueAsync(node);
        var principal = Principal(active);
        principal.Identities.Single().AddClaim(new Claim(type, Guid.NewGuid().ToString()));

        Assert.False(await SessionAccess.IsAllowedAsync(principal, node, _ct));
    }

    [Fact]
    public async Task ABindingMismatchDeniesOnlyThatPrincipalEvenOnAWarmGrant()
    {
        await using var node = CreateNode();
        var grant = await IssueAsync(node);
        var valid = Principal(grant);
        Assert.True(await SessionAccess.IsAllowedAsync(valid, node, _ct));
        foreach (var conflict in new[]
        {
            grant with { ActorUserId = _member },
            grant with { ActorTenantId = "Root" },
            grant with { ImpersonatedUserId = _actor },
            grant with { ImpersonatedTenantId = "Acme" }
        })
        {
            Assert.False(await SessionAccess.IsAllowedAsync(Principal(conflict), node, _ct));
            Assert.Equal((byte)0, await CachedStatusAsync(node, grant));
            Assert.True(await SessionAccess.IsAllowedAsync(valid, node, _ct));
        }
    }

    [Fact]
    public async Task OrdinaryUnboundPrincipalAndActiveImpersonationKeepTheirDistinctRules()
    {
        await using var node = CreateNode();
        var ordinary = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, "member"),
            new Claim(ClaimConstants.Tenant, "acme")
        ], "test"));
        Assert.True(await SessionAccess.IsAllowedAsync(ordinary, node, _ct));

        var active = await IssueAsync(node);
        Assert.True(await SessionAccess.IsAllowedAsync(Principal(active), node, _ct));
        var unknown = active with { Jti = Guid.NewGuid().ToString("N") };
        Assert.False(await SessionAccess.IsAllowedAsync(Principal(unknown), node, _ct));
        Assert.Equal((byte)2, await CachedStatusAsync(node, unknown));
        Assert.True(await SessionAccess.IsAllowedAsync(Principal(active), node, _ct));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFailedCacheWriteAfterCommitCannotKeepEitherWarmReaderActive(bool revoke)
    {
        await using var first = CreateNode();
        await using var second = CreateNode();
        var grant = await IssueAsync(first);
        var sibling = await IssueAsync(first);
        var principal = Principal(grant);
        Assert.True(await SessionAccess.IsAllowedAsync(principal, second, _ct));
        Assert.Equal((byte)0, await CachedStatusAsync(first, grant));
        Assert.Equal((byte)0, await CachedStatusAsync(second, grant));

        var fault = Substitute.For<HybridCache>();
        var failure = new IOException("Injected cache write failure.");
        fault.When(cache => cache.SetAsync(Arg.Any<string>(), Arg.Any<byte>(), Arg.Any<HybridCacheEntryOptions>(),
            Arg.Any<IEnumerable<string>?>(), Arg.Any<CancellationToken>()).AsTask()).Do(_ => throw failure);
        await using (var writer = _store.Open())
        {
            var service = new ImpersonationGrantService(writer, fault, TimeProvider.System);
            var observed = await Assert.ThrowsAsync<IOException>(async () =>
            {
                if (revoke)
                    await service.RevokeAsync(grant.Id, "reviewer", null, "closed", _ct);
                else
                    await service.MarkEndedByJtiAsync(grant.Jti, _ct);
            });
            Assert.Same(failure, observed);
            Assert.Null(writer.Database.CurrentTransaction);
        }

        await fault.Received(1).SetAsync($"impgrant:{grant.Jti}", (byte)1,
            Arg.Is<HybridCacheEntryOptions>(options => options.Expiration == TimeSpan.FromMinutes(5)
                && options.LocalCacheExpiration == TimeSpan.FromMinutes(1)
                && options.Flags == HybridCacheEntryFlags.DisableCompression),
            cancellationToken: _ct);
        await using var scope = first.CreateAsyncScope();
        var reader = scope.ServiceProvider.GetRequiredService<IImpersonationGrantService>();
        var persisted = await reader.GetByIdAsync(grant.Id, _ct);
        Assert.NotNull(persisted);
        Assert.Equal(revoke ? ImpersonationGrantStatus.Revoked : ImpersonationGrantStatus.Ended, persisted.Status);

        // Both readers still hold an active byte. Each must consult storage on
        // its first new request, without waiting for expiration or a retry.
        foreach (var node in new[] { first, second })
        {
            Assert.Equal((byte)0, await CachedStatusAsync(node, grant));
            Assert.False(await SessionAccess.IsAllowedAsync(principal, node, _ct));
            Assert.Equal((byte)1, await CachedStatusAsync(node, grant));
            Assert.True(await SessionAccess.IsAllowedAsync(Principal(sibling), node, _ct));
        }
    }

    [Fact]
    public async Task ACacheReadFailureDeniesAnOtherwiseValidImpersonation()
    {
        await using var issuingNode = CreateNode();
        var principal = Principal(await IssueAsync(issuingNode));
        Assert.True(await SessionAccess.IsAllowedAsync(principal, issuingNode, _ct));

        bool faulted = false;
        var offline = Substitute.For<HybridCache>();
        offline.WhenForAnyArgs(cache => cache.GetOrCreateAsync<byte>("probe",
            static _ => ValueTask.FromResult((byte)0), cancellationToken: _ct).AsTask())
            .Do(_ =>
            {
                faulted = true;
                throw new IOException("Injected cache read failure.");
            });
        await using var checkingNode = CreateNode(offline);
        Assert.False(await SessionAccess.IsAllowedAsync(principal, checkingNode, _ct));
        Assert.True(faulted);
    }

    [Fact]
    public async Task UnavailableStorageCannotAuthorizeFromAnActiveCacheEntry()
    {
        await using var node = CreateNode();
        var grant = await IssueAsync(node);
        Assert.True(await SessionAccess.IsAllowedAsync(Principal(grant), node, _ct));
        Assert.Equal((byte)0, await CachedStatusAsync(node, grant));

        // Simulate loss of the grant store only in this test's private SQLite database.
        await using var db = _store.Open();
        await db.Database.GetDbConnection().CloseAsync();
        Assert.False(await SessionAccess.IsAllowedAsync(Principal(grant), node, _ct));
    }

    private ServiceProvider CreateNode(HybridCache? cache = null)
    {
        var services = new ServiceCollection().AddLogging()
            .AddSingleton(TimeProvider.System)
            .AddScoped(_ => _store.Open())
            .AddScoped<IImpersonationGrantService, ImpersonationGrantService>();
        services.AddMultiTenant<AppTenantInfo>().WithInMemoryStore();
        services.AddHybridCache();
        if (cache is not null) services.AddSingleton(cache);
        return services.BuildServiceProvider(validateScopes: true);
    }

    private async Task<ImpersonationGrantDto> IssueAsync(IServiceProvider node)
    {
        await using var scope = node.CreateAsyncScope();
        var grants = scope.ServiceProvider.GetRequiredService<IImpersonationGrantService>();
        var now = DateTime.UtcNow;
        return await grants.CreateAsync(new CreateGrantInput(Guid.NewGuid().ToString("N"),
            _actor, null, "root", _member, null, "acme", "review", now, now.AddMinutes(10),
            null, null, null), _ct);
    }

    private ValueTask<byte> CachedStatusAsync(IServiceProvider node, ImpersonationGrantDto grant) =>
        node.GetRequiredService<HybridCache>().GetOrCreateAsync<byte>($"impgrant:{grant.Jti}",
            static _ => throw new InvalidOperationException("Expected an existing grant cache entry."),
            cancellationToken: _ct);

    private static ClaimsPrincipal Principal(ImpersonationGrantDto grant) => new(new ClaimsIdentity([
        new Claim(JwtRegisteredClaimNames.Sub, grant.ImpersonatedUserId),
        new Claim(ClaimTypes.NameIdentifier, grant.ImpersonatedUserId),
        new Claim(ClaimConstants.Tenant, grant.ImpersonatedTenantId),
        new Claim(ClaimConstants.ActorSubject, grant.ActorUserId),
        new Claim(ClaimConstants.ActorTenant, grant.ActorTenantId),
        new Claim(JwtRegisteredClaimNames.Jti, grant.Jti)
    ], "test"));
}
