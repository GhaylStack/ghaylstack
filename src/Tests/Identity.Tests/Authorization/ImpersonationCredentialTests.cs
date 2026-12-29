using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Finbuckle.MultiTenant.Abstractions;
using Finbuckle.MultiTenant.Extensions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.EndImpersonation;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.StartImpersonation;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.RefreshToken;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1.Impersonation.EndImpersonation;
using GhaylStack.Modules.Identity.Features.v1.Impersonation.StartImpersonation;
using GhaylStack.Modules.Identity.Features.v1.Tokens.RefreshToken;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;

namespace Identity.Tests.Authorization;

// Separate SQLite connections model a shared store and a dedicated tenant.
// The same subject exists in both so a mistaken fallback returns a real account.
public sealed class ImpersonationCredentialTests : IAsyncLifetime
{
    private const string Home = MultitenancyConstants.Root.Id;
    private const string Dedicated = "acme";
    private const string Shared = "beta";
    private readonly string _subject = Guid.NewGuid().ToString();
    private readonly string _peer = Guid.NewGuid().ToString();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly IdentityAcceptanceStore _shared = new();
    private readonly IdentityAcceptanceStore _dedicated = new();
    private readonly ISecurityAudit _audit = Substitute.For<ISecurityAudit>();
    private readonly ServiceProvider _services;
    private readonly Clock _clock = new();
    private Action<IdentityDbContext>? _onSharedSave;

    public ImpersonationCredentialTests()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["JwtOptions:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)),
            ["JwtOptions:Issuer"] = "local-issuer",
            ["JwtOptions:Audience"] = "local-audience"
        }).Build();
        var metadata = Substitute.For<IRequestContext>();
        metadata.ClientId.Returns("operator-app");
        metadata.IpAddress.Returns("192.0.2.10");
        metadata.UserAgent.Returns("local-test");
        var services = new ServiceCollection().AddLogging().AddMetrics()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<TimeProvider>(_clock)
            .AddSingleton<IdentityMetrics>()
            .AddSingleton(_audit)
            .AddSingleton(metadata)
            .AddScoped<ICurrentUserService, CurrentUserService>()
            .AddScoped<ICurrentUser>(sp => sp.GetRequiredService<ICurrentUserService>())
            .AddScoped(SelectStore)
            .AddScoped<IIdentityService, IdentityService>()
            .AddScoped<IGroupRoleService, GroupRoleService>()
            .AddScoped<ISessionService, SessionService>()
            .AddScoped<ITokenService, TokenService>()
            .AddScoped<IImpersonationGrantService, ImpersonationGrantService>()
            .AddScoped<StartImpersonationCommandHandler>()
            .AddScoped<EndImpersonationCommandHandler>()
            .AddScoped<RefreshTokenCommandHandler>();
        services.AddMultiTenant<AppTenantInfo>().WithInMemoryStore();
        services.AddIdentityCore<GhaylUser>().AddRoles<GhaylRole>().AddEntityFrameworkStores<IdentityDbContext>();
        services.AddHybridCache();
        services.ConfigureJwtAuth();
        _services = services.BuildServiceProvider(validateScopes: true);
    }

    public async ValueTask InitializeAsync()
    {
        await _shared.InitializeAsync();
        await _dedicated.InitializeAsync();
        await using var scope = _services.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        foreach (string tenant in new[] { Home, Dedicated, Shared })
            Assert.True(await catalog.AddAsync(Tenant(tenant)));

        await SeedAsync(_shared, Home, _subject, "Operator");
        await SeedAsync(_dedicated, Dedicated, _subject, "Reader");
        await SeedAsync(_shared, Shared, _peer, "Reviewer");
    }

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await _dedicated.DisposeAsync();
        await _shared.DisposeAsync();
    }

    [Fact]
    public async Task ASharedSubjectIdUsesOnlyTheDedicatedTargetsDirectRoleAndKeepsTheGrantAtHome()
    {
        string reason = new string('a', 498) + "\U0001F4CB";
        var started = await StartAsync(Dedicated, _subject, reason);
        var principal = await AuthenticateAsync(started.AccessToken);
        Assert.Equal(_subject, principal.FindFirst(ClaimConstants.ActorSubject)?.Value);
        Assert.Equal(Home, principal.FindFirst(ClaimConstants.ActorTenant)?.Value);
        Assert.Equal(Dedicated, principal.FindFirst(ClaimConstants.Tenant)?.Value);
        Assert.Equal("Reader", Assert.Single(principal.FindAll(ClaimTypes.Role)).Value);
        Assert.Null(principal.FindFirst(ClaimConstants.SessionId));
        Assert.Null(principal.FindFirst("locale"));
        Assert.Equal(_clock.GetUtcNow().AddMinutes(15).UtcDateTime, started.AccessTokenExpiresAt);

        await using var root = _shared.Open(Home);
        await using var target = _dedicated.Open(Dedicated);
        var grant = await root.ImpersonationGrants.SingleAsync(_ct);
        Assert.Equal(Assert.Single(principal.FindAll(JwtRegisteredClaimNames.Jti)).Value, grant.Jti);
        Assert.Equal(_subject, grant.ActorUserId);
        Assert.Equal(_subject, grant.ImpersonatedUserId);
        Assert.Equal(("Operator", "Reader"), (grant.ActorUserName, grant.ImpersonatedUserName));
        Assert.Equal((Home, Dedicated), (grant.ActorTenantId, grant.ImpersonatedTenantId));
        Assert.Equal(reason, grant.Reason);
        Assert.Equal(("operator-app", "192.0.2.10", "local-test"), (grant.ClientId, grant.IpAddress, grant.UserAgent));
        Assert.Equal(started.AccessTokenExpiresAt, grant.ExpiresAtUtc);
        Assert.False(await target.ImpersonationGrants.AnyAsync(_ct));
        await AssertNoSessionAsync(root);
        await AssertNoSessionAsync(target);
        await _audit.Received(1).ImpersonationStartedAsync(_subject, Home, _subject, Dedicated,
            "operator-app", "192.0.2.10", "local-test", reason, _ct);
    }

    [Theory]
    [InlineData(false, true, "Identity.UserDeactivated")]
    [InlineData(true, false, "Identity.EmailNotConfirmed")]
    public async Task IneligibleTargetCannotFallBackToActiveHomeAccount(bool active, bool confirmed, string key)
    {
        await using var target = _dedicated.Open(Dedicated);
        var user = await target.Users.SingleAsync(_ct);
        user.IsActive = active;
        user.EmailConfirmed = confirmed;
        await target.SaveChangesAsync(_ct);

        var error = await Assert.ThrowsAsync<UnauthorizedException>(() => StartAsync(Dedicated, _subject));
        Assert.Equal(key, error.MessageKey);
        await using var root = _shared.Open(Home);
        Assert.False(await root.ImpersonationGrants.AnyAsync(_ct));
        Assert.False(await target.ImpersonationGrants.AnyAsync(_ct));
        Assert.Empty(_audit.ReceivedCalls());
    }

    [Fact]
    public async Task ReturningToTheActorClosesTheGrantAndRotatesOnlyTheHomeCredential()
    {
        var started = await StartAsync(Shared, _peer);
        var principal = await AuthenticateAsync(started.AccessToken);
        var issued = await EndAsync(Shared, principal);

        var actor = await AuthenticateAsync(issued.AccessToken);
        Assert.Equal(Home, actor.FindFirst(ClaimConstants.Tenant)?.Value);
        Assert.Equal(_subject, actor.FindFirst(ClaimTypes.NameIdentifier)?.Value);
        Assert.Null(actor.FindFirst(ClaimConstants.ActorSubject));
        Assert.Null(actor.FindFirst(ClaimConstants.ActorTenant));
        string session = Assert.Single(actor.FindAll(ClaimConstants.SessionId)).Value;
        Assert.True(Guid.TryParseExact(session, "D", out var id));
        Assert.NotEqual(Guid.Empty, id);
        await AssertDeniedAsync(started.AccessToken);

        await using var db = _shared.Open(Home);
        var grant = await db.ImpersonationGrants.AsNoTracking().SingleAsync(_ct);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime, grant.EndedAtUtc);
        Assert.Null(grant.RevokedAtUtc);
        await _audit.Received(1).ImpersonationEndedAsync(_subject, Home, _peer, Shared, "operator-app", _ct);
        await AssertBoundAsync(db, id, issued.RefreshToken, issued.RefreshTokenExpiresAt);

        var command = new RefreshTokenCommand(issued.AccessToken, issued.RefreshToken);
        await Assert.ThrowsAsync<UnauthorizedException>(() => RefreshAsync(Dedicated, command));
        var replacement = await RefreshAsync(Home, command);
        Assert.NotEqual(issued.RefreshToken, replacement.RefreshToken);
        await AssertBoundAsync(db, id, replacement.RefreshToken, replacement.RefreshTokenExpiryTime);
        var renewed = await AuthenticateAsync(replacement.Token);
        Assert.Equal(session, Assert.Single(renewed.FindAll(ClaimConstants.SessionId)).Value);
        await Assert.ThrowsAsync<UnauthorizedException>(() => RefreshAsync(Home, command));

        await using var target = _shared.Open(Shared);
        await using var duplicate = _dedicated.Open(Dedicated);
        await AssertNoSessionAsync(target);
        await AssertNoSessionAsync(duplicate);
        await using var scope = Scope(Home);
        var sessions = scope.ServiceProvider.GetRequiredService<ISessionService>();
        Assert.True(await sessions.RevokeSessionForAdminAsync(id, _subject, "finished", _ct));
        await AssertDeniedAsync(issued.AccessToken);
        await AssertDeniedAsync(replacement.Token);
        var revoked = await Assert.ThrowsAsync<UnauthorizedException>(() =>
            RefreshAsync(Home, new RefreshTokenCommand(replacement.Token, replacement.RefreshToken)));
        Assert.Equal("Identity.SessionRevoked", revoked.MessageKey);
    }

    [Fact]
    public async Task ASessionWithTheSameUserAndIdInTheSelectedStoreCannotRestoreARevokedHomeCredential()
    {
        var started = await StartAsync(Shared, _peer);
        var issued = await EndAsync(Shared, await AuthenticateAsync(started.AccessToken));
        var actor = await AuthenticateAsync(issued.AccessToken);
        var id = Guid.Parse(Assert.Single(actor.FindAll(ClaimConstants.SessionId)).Value);
        await using var other = _dedicated.Open(Dedicated);
        other.UserSessions.Add(UserSession.Create(_subject, Guid.NewGuid().ToString("N"), "192.0.2.10",
            "local-test", issued.RefreshTokenExpiresAt, sessionId: id));
        await other.SaveChangesAsync(_ct);

        await using var home = Scope(Home);
        var sessions = home.ServiceProvider.GetRequiredService<ISessionService>();
        Assert.True(await sessions.RevokeSessionForAdminAsync(id, _subject, "finished", _ct));
        await using var selected = Scope(Dedicated);
        Assert.False(await SessionAccess.IsAllowedAsync(actor, selected.ServiceProvider, _ct));
        Assert.True(await BoundSession.IsActiveAsync(selected.ServiceProvider, Dedicated, _subject, id, _ct));
        await AssertDeniedAsync(issued.AccessToken);
    }

    [Fact]
    public async Task ExactGrantExpiryOnTheInjectedClockDeniesAnOtherwiseValidBearer()
    {
        var started = await StartAsync(Dedicated, _subject);
        _clock.Now = new DateTimeOffset(started.AccessTokenExpiresAt).AddTicks(-1);
        await AuthenticateAsync(started.AccessToken);
        _clock.Now = _clock.Now.AddTicks(1);
        await AssertDeniedAsync(started.AccessToken);
    }

    [Fact]
    public async Task AnonymousOrOrdinarySessionsCannotRequestActorCredentials()
    {
        await Assert.ThrowsAsync<UnauthorizedException>(() => EndAsync(Shared, new ClaimsPrincipal()));
        var ordinary = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, _peer),
            new Claim(ClaimConstants.Tenant, Shared)
        ], "test"));
        var failure = await Assert.ThrowsAsync<CustomException>(() => EndAsync(Shared, ordinary));
        Assert.Equal("Identity.NotAnImpersonationSession", failure.MessageKey);
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, failure.StatusCode);
        await using var root = _shared.Open(Home);
        await using var target = _shared.Open(Shared);
        await AssertNoSessionAsync(root);
        await AssertNoSessionAsync(target);
        Assert.Empty(_audit.ReceivedCalls());
    }

    [Fact]
    public async Task MissingOriginalActorClosesTheGrantWithoutIssuingAReplacementSession()
    {
        var started = await StartAsync(Shared, _peer);
        var principal = await AuthenticateAsync(started.AccessToken);
        await using var db = _shared.Open(Home);
        db.Users.Remove(await db.Users.SingleAsync(_ct));
        await db.SaveChangesAsync(_ct);

        var failure = await Assert.ThrowsAsync<NotFoundException>(() => EndAsync(Shared, principal));
        Assert.Equal("Identity.OriginalActorNotFound", failure.MessageKey);
        Assert.False(await db.UserSessions.AnyAsync(_ct));
        await AssertDeniedAsync(started.AccessToken);
        await _audit.DidNotReceive().ImpersonationEndedAsync(_subject, Home, _peer, Shared, "operator-app", _ct);
    }

    [Fact]
    public async Task SelectingTheDedicatedTenantAfterAuthenticationMustRetainTheSameGrantDecision()
    {
        var started = await StartAsync(Dedicated, _subject);
        var principal = await AuthenticateAsync(started.AccessToken);
        await using var selected = Scope(Dedicated);

        // The hub filter uses the selected invocation scope after the initial bearer check.
        bool allowed = await SessionAccess.IsAllowedAsync(principal, selected.ServiceProvider, _ct);
        var nextRequest = await BearerAsync(started.AccessToken);

        Assert.Equal((true, true), (allowed, nextRequest.Succeeded));
    }

    [Fact]
    public async Task AGrantIssuedWhileTheOperatorHasSelectedADedicatedTenantMustAuthenticateBeforeTenantResolution()
    {
        var started = await StartAsync(Dedicated, _subject, selected: Dedicated);
        var principal = await AuthenticateAsync(started.AccessToken);
        Assert.Equal(Home, principal.FindFirst(ClaimConstants.ActorTenant)?.Value);
        Assert.Equal(Dedicated, principal.FindFirst(ClaimConstants.Tenant)?.Value);
    }

    [Fact]
    public async Task ReturningFromADedicatedTenantMustInvalidateTheOriginalBearer()
    {
        var started = await StartAsync(Dedicated, _subject);
        var principal = await AuthenticateAsync(started.AccessToken);
        var returned = await EndAsync(Dedicated, principal);
        var actor = await AuthenticateAsync(returned.AccessToken);
        Assert.Equal(Home, actor.FindFirst(ClaimConstants.Tenant)?.Value);

        var old = await BearerAsync(started.AccessToken);
        await using var home = _shared.Open(Home);
        var grant = await home.ImpersonationGrants.SingleAsync(_ct);
        Assert.Equal((true, false), (grant.IsTerminal, old.Succeeded));
    }

    [Fact]
    public async Task EndingTheHomeGrantMustNotCloseADifferentDedicatedGrantWithTheSameTokenId()
    {
        var started = await StartAsync(Dedicated, _subject);
        var principal = await AuthenticateAsync(started.AccessToken);
        var tokenId = Assert.Single(principal.FindAll(JwtRegisteredClaimNames.Jti)).Value;
        var now = _clock.GetUtcNow().UtcDateTime;
        await using var target = _dedicated.Open(Dedicated);
        target.ImpersonationGrants.Add(ImpersonationGrant.Create(
            Guid.NewGuid(), tokenId, Guid.NewGuid().ToString(), null, Dedicated,
            _subject, null, Dedicated, "independent review", now, now.AddMinutes(5)));
        await target.SaveChangesAsync(_ct);

        await EndAsync(Dedicated, principal);

        await using var root = _shared.Open(Home);
        var original = await root.ImpersonationGrants.AsNoTracking().SingleAsync(_ct);
        var unrelated = await target.ImpersonationGrants.AsNoTracking().SingleAsync(_ct);
        Assert.Equal((true, false), (original.IsTerminal, unrelated.IsTerminal));
    }

    [Fact]
    public async Task FailedGrantClosureMustNotLeaveBothCredentialsUsable()
    {
        var started = await StartAsync(Shared, _peer);
        var principal = await AuthenticateAsync(started.AccessToken);
        await using var scope = Scope(Shared);
        var provider = scope.ServiceProvider;
        provider.GetRequiredService<ICurrentUserService>().SetCurrentUser(principal);
        bool attempted = false;
        _onSharedSave = database =>
        {
            Assert.Contains(database.ChangeTracker.Entries<ImpersonationGrant>(),
                entry => entry.Entity.EndedAtUtc.HasValue);
            attempted = true;
            throw new IOException("Injected grant transition failure.");
        };

        TokenResponse? returned = null;
        var failure = await Record.ExceptionAsync(async () =>
        {
            returned = await provider.GetRequiredService<EndImpersonationCommandHandler>()
                .Handle(new EndImpersonationCommand(), _ct);
        });

        Assert.True(attempted);
        Assert.NotNull(failure);
        Assert.Null(returned);
        await using var home = _shared.Open(Home);
        await AssertNoSessionAsync(home);
    }

    private async Task<ImpersonationResponse> StartAsync(
        string tenant, string subject, string? reason = null, string selected = Home)
    {
        await using var scope = Scope(selected);
        var provider = scope.ServiceProvider;
        var accessor = provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var previous = accessor.MultiTenantContext;
        var caller = new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, _subject),
            new Claim(ClaimTypes.Name, "Operator"),
            new Claim(ClaimTypes.Role, "Operator"),
            new Claim(ClaimConstants.Tenant, Home),
            new Claim(ClaimConstants.SessionId, Guid.NewGuid().ToString())
        ], "test"));
        provider.GetRequiredService<ICurrentUserService>().SetCurrentUser(caller);
        try
        {
            return await provider.GetRequiredService<StartImpersonationCommandHandler>()
                .Handle(new StartImpersonationCommand(subject, tenant, reason, 15), _ct);
        }
        finally
        {
            Assert.Same(previous, accessor.MultiTenantContext);
        }
    }

    private async Task<TokenResponse> EndAsync(string tenant, ClaimsPrincipal principal)
    {
        await using var scope = Scope(tenant);
        var provider = scope.ServiceProvider;
        provider.GetRequiredService<ICurrentUserService>().SetCurrentUser(principal);
        var response = await provider.GetRequiredService<EndImpersonationCommandHandler>()
            .Handle(new EndImpersonationCommand(), _ct);
        Assert.Equal(tenant, provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>()
            .MultiTenantContext.TenantInfo?.Id);
        return response;
    }

    private async Task<RefreshTokenCommandResponse> RefreshAsync(string tenant, RefreshTokenCommand command)
    {
        await using var scope = Scope(tenant);
        return await scope.ServiceProvider.GetRequiredService<RefreshTokenCommandHandler>().Handle(command, _ct);
    }

    private async Task<ClaimsPrincipal> AuthenticateAsync(string token)
    {
        var result = await BearerAsync(token);
        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.NotNull(result.Principal);
        return result.Principal;
    }

    private async Task AssertDeniedAsync(string token)
    {
        var result = await BearerAsync(token);
        Assert.False(result.Succeeded);
        Assert.Equal("Inactive session or impersonation grant", result.Failure?.Message);
    }

    private async Task<AuthenticateResult> BearerAsync(string token)
    {
        // Authenticate in a fresh request before tenant selection.
        await using var scope = Scope(null);
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider, RequestAborted = _ct };
        http.Request.Headers.Authorization = $"Bearer {token}";
        return await http.AuthenticateAsync(JwtBearerDefaults.AuthenticationScheme);
    }

    private async Task AssertNoSessionAsync(IdentityDbContext db)
    {
        Assert.False(await db.UserSessions.AnyAsync(_ct));
        Assert.Null((await db.Users.AsNoTracking().SingleAsync(_ct)).RefreshToken);
    }

    private async Task AssertBoundAsync(IdentityDbContext db, Guid id, string refresh, DateTime expires)
    {
        var session = await db.UserSessions.AsNoTracking().SingleAsync(_ct);
        Assert.Equal(id, session.Id);
        Assert.Equal(_subject, session.UserId);
        Assert.Equal(BoundSession.Fingerprint(refresh), session.RefreshTokenHash);
        Assert.Equal(expires, session.ExpiresAt);
        var actor = await db.Users.AsNoTracking().SingleAsync(_ct);
        Assert.Equal(IdentityService.HashToken(refresh), actor.RefreshToken);
        Assert.Equal(expires, actor.RefreshTokenExpiryTime);
    }

    private async Task SeedAsync(IdentityAcceptanceStore store, string tenant, string userId, string roleName)
    {
        await using var db = store.Open(tenant);
        var user = new GhaylUser
        {
            Id = userId, UserName = roleName, NormalizedUserName = roleName.ToUpperInvariant(),
            FirstName = roleName, EmailConfirmed = true, IsActive = true, Locale = "ar"
        };
        var role = new GhaylRole(roleName);
        db.AddRange(user, role, new IdentityUserRole<string> { UserId = userId, RoleId = role.Id });
        if (tenant == Dedicated)
        {
            var group = Group.Create("Scoped");
            var inherited = new GhaylRole("Indirect");
            db.AddRange(group, inherited, GroupRole.Create(group.Id, inherited.Id), UserGroup.Create(userId, group.Id));
        }
        await db.SaveChangesAsync(_ct);
    }

    private AsyncServiceScope Scope(string? tenant)
    {
        var scope = _services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<IMultiTenantContextSetter>().MultiTenantContext =
            new MultiTenantContext<AppTenantInfo>(tenant is null ? null : Tenant(tenant));
        return scope;
    }

    private IdentityDbContext SelectStore(IServiceProvider provider)
    {
        var accessor = provider.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var database = accessor.MultiTenantContext.TenantInfo?.Id switch
        {
            null or Home or Shared => _shared.Open(accessor),
            Dedicated => _dedicated.Open(accessor),
            _ => throw new InvalidOperationException("Unexpected synthetic tenant.")
        };
        if (accessor.MultiTenantContext.TenantInfo is null && _onSharedSave is { } probe)
        {
            database.SavingChanges += (_, _) => probe(database);
        }
        return database;
    }

    private static AppTenantInfo Tenant(string id) => new(id, id) { IsActive = true, ValidUpto = DateTime.MaxValue };

    private sealed class Clock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
