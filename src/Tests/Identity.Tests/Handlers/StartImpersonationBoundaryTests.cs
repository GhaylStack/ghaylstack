using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Security.Claims;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.StartImpersonation;
using GhaylStack.Modules.Identity.Features.v1.Impersonation.StartImpersonation;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Identity.Tests.Handlers;

public sealed class StartImpersonationBoundaryTests
{
    private const string Home = "acme";
    private const string Member = "member";
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly Guid _actor = Guid.NewGuid();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly ITokenService _issuer = Substitute.For<ITokenService>();
    private readonly IImpersonationGrantService _grants = Substitute.For<IImpersonationGrantService>();
    private readonly ISecurityAudit _audit = Substitute.For<ISecurityAudit>();
    private readonly StartImpersonationCommand _request = new(Member, Home, null);

    [Theory]
    [InlineData(null, Home, false, "Error.AuthenticationFailed")]
    [InlineData("malformed", Home, true, "Error.AuthenticationFailed")]
    [InlineData("00000000-0000-0000-0000-000000000000", Home, true, "Error.AuthenticationFailed")]
    [InlineData(null, null, true, "Error.InvalidTenant")]
    [InlineData(null, "  ", true, "Error.InvalidTenant")]
    public async Task InvalidCallerIsRejectedBeforeAnyAccountLookup(
        string? actor, string? home, bool authenticated, string key)
    {
        var user = new CurrentUserService();
        var principal = new ClaimsIdentity(authenticated ? "test" : null);
        principal.AddClaim(new Claim(ClaimTypes.NameIdentifier, actor ?? _actor.ToString()));
        if (home is not null) principal.AddClaim(new Claim(ClaimConstants.Tenant, home));
        user.SetCurrentUser(new ClaimsPrincipal(principal));

        var error = await Assert.ThrowsAsync<UnauthorizedException>(() => Handler(user).Handle(_request, _ct).AsTask());

        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
        Assert.Equal(key, error.MessageKey);
        NoLookupOrIssue();
    }

    [Theory]
    [InlineData(ClaimConstants.Tenant, "other")]
    [InlineData(ClaimConstants.Tenant, "acme")]
    [InlineData("TENANT", "acme")]
    [InlineData(JwtRegisteredClaimNames.Sub, "invalid")]
    [InlineData(JwtRegisteredClaimNames.Sub, "13aacdb0-788a-4dbb-8e68-950854328e4a")]
    [InlineData(ClaimTypes.NameIdentifier, "conflict")]
    public async Task ConflictingSignedIdentityCannotOverrideCallerContext(string type, string value)
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAuthenticated().Returns(true);
        user.GetUserId().Returns(_actor);
        user.GetTenant().Returns(Home);
        List<Claim> claims = [new(type, value)];
        if (type == ClaimConstants.Tenant && value == Home)
            claims.Add(new Claim(ClaimConstants.Tenant, Home));
        user.GetUserClaims().Returns(claims);

        await Assert.ThrowsAsync<UnauthorizedException>(() => Handler(user).Handle(_request, _ct).AsTask());
        NoLookupOrIssue();
    }

    [Theory]
    [InlineData(ClaimConstants.ActorSubject, "")]
    [InlineData(ClaimConstants.ActorTenant, "root")]
    [InlineData("ACT_TENANT", " ")]
    [InlineData("ACT_SUB", "prior-operator")]
    public async Task EitherActorMarkerPreventsNesting(string type, string value)
    {
        var error = await Assert.ThrowsAsync<CustomException>(() =>
            Handler(Caller(Home, new Claim(type, value))).Handle(_request, _ct).AsTask());

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal("Identity.EndImpersonationFirst", error.MessageKey);
        NoLookupOrIssue();
    }

    [Theory]
    [InlineData(Home, "globex")]
    [InlineData("ROOT", Home)]
    [InlineData("root ", Home)]
    public async Task CrossingTenantsRequiresAnExactRootHome(string home, string target)
    {
        var error = await Assert.ThrowsAsync<ForbiddenException>(() =>
            Handler(Caller(home)).Handle(_request with { TargetTenantId = target }, _ct).AsTask());

        Assert.Equal(HttpStatusCode.Forbidden, error.StatusCode);
        Assert.Equal("Identity.CrossTenantImpersonationRestricted", error.MessageKey);
        NoLookupOrIssue();
    }

    [Theory]
    [InlineData(" ", Home, null, "Validation.UserIdRequired")]
    [InlineData(Member, "\t", null, "Validation.TenantRequired")]
    [InlineData(Member, Home, -1, "Validation.ImpersonationDurationRange")]
    [InlineData(Member, Home, 0, "Validation.ImpersonationDurationRange")]
    [InlineData(Member, Home, 61, "Validation.ImpersonationDurationRange")]
    public async Task BothValidationAndDirectDispatchRejectInvalidInput(
        string member, string tenant, int? minutes, string key)
    {
        var command = new StartImpersonationCommand(member, tenant, null, minutes);
        var validation = new StartImpersonationCommandValidator(SharedResourcesLocalizerFactory.Create());
        Assert.False((await validation.ValidateAsync(command, _ct)).IsValid);

        var error = await Assert.ThrowsAsync<CustomException>(() => Handler().Handle(command, _ct).AsTask());

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal(key, error.MessageKey);
        if (minutes.HasValue) Assert.Equal(60, Assert.Single(error.MessageArgs));
        NoLookupOrIssue();
    }

    [Fact]
    public async Task ReasonLimitCountsUtf16UnitsBeforeTrimming()
    {
        string reason = new string(' ', 499) + "\U0001F4CB";
        var error = await Assert.ThrowsAsync<CustomException>(() =>
            Handler().Handle(_request with { Reason = reason }, _ct).AsTask());

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal("Validation.ReasonMaxLength", error.MessageKey);
        NoLookupOrIssue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NeitherAnAliasNorADifferentGuidFormatAllowsSelfImpersonation(bool alias)
    {
        string subject = _actor.ToString("N");
        if (alias) Project(subject, [new Claim(JwtRegisteredClaimNames.Sub, subject)]);
        var command = alias ? _request : _request with { TargetUserId = subject };
        var error = await Assert.ThrowsAsync<CustomException>(() => Handler().Handle(command, _ct).AsTask());

        Assert.Equal(HttpStatusCode.BadRequest, error.StatusCode);
        Assert.Equal("Identity.CannotImpersonateYourself", error.MessageKey);
        await _identity.Received(alias ? 1 : 0).BuildClaimsForUserAsync(Arg.Any<string>(), Home, _ct);
        NoIssue();
    }

    [Fact]
    public async Task UnknownTargetIsNotFoundWithoutIssuingACredential()
    {
        var error = await Assert.ThrowsAsync<NotFoundException>(() => Handler().Handle(_request, _ct).AsTask());

        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
        Assert.Equal("Identity.TargetUserNotFound", error.MessageKey);
        await _identity.Received(1).BuildClaimsForUserAsync(Member, Home, _ct);
        NoIssue();
    }

    [Theory]
    [InlineData(ClaimTypes.NameIdentifier, "another")]
    [InlineData(JwtRegisteredClaimNames.Sub, Member)]
    [InlineData(ClaimConstants.Tenant, Home)]
    [InlineData(ClaimConstants.Tenant, "other")]
    [InlineData("TENANT", Home)]
    [InlineData(ClaimConstants.ActorSubject, "operator")]
    [InlineData(ClaimConstants.ActorTenant, "root")]
    [InlineData(ClaimConstants.SessionId, "13aacdb0-788a-4dbb-8e68-950854328e4a")]
    [InlineData("JTI", "shadow")]
    public async Task AmbiguousOrAlreadyBoundTargetClaimsNeverReachTheIssuer(string type, string value)
    {
        Project(Member, [new(JwtRegisteredClaimNames.Sub, Member), new(ClaimConstants.Tenant, Home), new(type, value)]);

        await Assert.ThrowsAsync<UnauthorizedException>(() => Handler().Handle(_request, _ct).AsTask());
        NoIssue();
    }

    [Theory]
    [InlineData("different", Member, Home)]
    [InlineData(Member, "different", Home)]
    [InlineData(Member, Member, "Acme")]
    [InlineData(Member, Member, null)]
    [InlineData(Member, null, Home)]
    public async Task ResolvedSubjectAndSignedTargetMustMatchTheRequest(string subject, string? user, string? tenant)
    {
        List<Claim> claims = [];
        if (user is not null) claims.Add(new Claim(JwtRegisteredClaimNames.Sub, user));
        if (tenant is not null) claims.Add(new Claim(ClaimConstants.Tenant, tenant));
        Project(subject, claims);

        await Assert.ThrowsAsync<UnauthorizedException>(() => Handler().Handle(_request, _ct).AsTask());
        NoIssue();
    }

    [Fact]
    public async Task CancellationIsObservedBeforeLookup()
    {
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Handler().Handle(_request, stop.Token).AsTask());

        Assert.Equal(stop.Token, error.CancellationToken);
        NoLookupOrIssue();
    }

    private CurrentUserService Caller(string tenant, params Claim[] additional)
    {
        var user = new CurrentUserService();
        user.SetCurrentUser(new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.NameIdentifier, _actor.ToString()),
            new Claim(ClaimConstants.Tenant, tenant), .. additional
        ], "test")));
        return user;
    }

    private void Project(string subject, IEnumerable<Claim> claims) =>
        _identity.BuildClaimsForUserAsync(Member, Home, _ct).Returns(((string, IEnumerable<Claim>)?)(subject, claims));

    private StartImpersonationCommandHandler Handler(ICurrentUser? user = null) =>
        new(_identity, _issuer, _audit, user ?? Caller(Home), Substitute.For<IRequestContext>(), _grants,
            TimeProvider.System, NullLogger<StartImpersonationCommandHandler>.Instance);

    private void NoLookupOrIssue()
    {
        Assert.Empty(_identity.ReceivedCalls());
        NoIssue();
    }

    private void NoIssue()
    {
        Assert.Empty(_issuer.ReceivedCalls());
        Assert.Empty(_grants.ReceivedCalls());
        Assert.Empty(_audit.ReceivedCalls());
    }
}
