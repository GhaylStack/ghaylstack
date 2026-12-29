using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.StartImpersonation;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Features.v1.Impersonation.StartImpersonation;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.Extensions;

namespace Identity.Tests.Handlers;

public sealed class StartImpersonationAuditTests : IAsyncLifetime
{
    private const string Home = MultitenancyConstants.Root.Id;
    private const string Tenant = "acme";
    private const string Member = "member";
    private const string Reason = "  support review  ";
    private readonly StartImpersonationCommand _command = new(Member, Tenant, Reason, 15);
    private readonly Guid _actor = Guid.NewGuid();
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly IdentityAcceptanceStore _database = new();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly ITokenService _issuer = Substitute.For<ITokenService>();
    private readonly ISecurityAudit _audit = Substitute.For<ISecurityAudit>();
    private readonly ILogger<StartImpersonationCommandHandler> _log = Substitute.For<ILogger<StartImpersonationCommandHandler>>();
    private readonly ServiceProvider _services;
    private readonly Clock _clock = new();
    private string? _issuedJti;

    public StartImpersonationAuditTests()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddHybridCache();
        _services = services.BuildServiceProvider(validateScopes: true);
        _log.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        List<Claim> projection =
        [
            new(JwtRegisteredClaimNames.Sub, Member),
            new(ClaimConstants.Tenant, Tenant),
            new(ClaimTypes.Name, " "),
            new(JwtRegisteredClaimNames.Name, "Member Name")
        ];
        _identity.BuildClaimsForUserAsync(Member, Tenant, Arg.Any<CancellationToken>())
            .Returns(((string, IEnumerable<Claim>)?)(Member, projection));
        _issuer.IssueAccessOnlyAsync(Member, Arg.Any<IEnumerable<Claim>>(), Arg.Any<TimeSpan?>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _issuedJti = call.Arg<IEnumerable<Claim>>().Single(c => c.Type == JwtRegisteredClaimNames.Jti).Value;
                return ("synthetic-access", _clock.Now.AddMinutes(7));
            });
    }

    public ValueTask InitializeAsync() => _database.InitializeAsync();

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(1)]
    [InlineData(60)]
    public async Task SavedGrantUsesIssuerExpiryAndOnlyAuditGetsMetadataFallbacks(int? minutes)
    {
        await using var db = _database.Open(Home);
        var command = _command with { DurationMinutes = minutes, Reason = null };
        var validator = new StartImpersonationCommandValidator(SharedResourcesLocalizerFactory.Create());
        Assert.True((await validator.ValidateAsync(command, _ct)).IsValid);
        var result = await Handler(Grants(db)).Handle(command, _ct);

        TimeSpan? duration = minutes.HasValue ? TimeSpan.FromMinutes(minutes.Value) : null;
        await _issuer.Received(1).IssueAccessOnlyAsync(Member, Arg.Any<IEnumerable<Claim>>(), duration, _ct);
        Assert.Single(_issuer.ReceivedCalls());
        Assert.Equal(new ImpersonationResponse("synthetic-access", _clock.Now.AddMinutes(7), _actor.ToString(),
            Home, Member, Tenant), result);
        await using var view = _database.Open(Home);
        var saved = await view.ImpersonationGrants.AsNoTracking().SingleAsync(_ct);
        Assert.True(Guid.TryParseExact(_issuedJti, "N", out var id));
        Assert.NotEqual(Guid.Empty, id);
        Assert.Equal(_issuedJti, saved.Jti);
        Assert.Equal(_clock.Now, saved.StartedAtUtc);
        Assert.Equal(result.AccessTokenExpiresAt, saved.ExpiresAtUtc);
        Assert.Equal(("Operator", "Member Name"), (saved.ActorUserName, saved.ImpersonatedUserName));
        Assert.Null(saved.ClientId);
        Assert.Null(saved.IpAddress);
        Assert.Null(saved.UserAgent);
        Assert.Empty(saved.Reason);
        Assert.False(saved.IsTerminal);
        await _audit.Received(1).ImpersonationStartedAsync(_actor.ToString(), Home, Member, Tenant,
            "unknown", "unknown", "unknown", string.Empty, _ct);
        AssertSafeLog(LogLevel.Warning, "ImpersonationStarted");
    }

    [Theory]
    [InlineData(" ", 1)]
    [InlineData("synthetic-access", -1)]
    [InlineData("synthetic-access", 0)]
    public async Task MissingOrAlreadyExpiredAccessCannotProduceAGrant(string access, int offsetTicks)
    {
        await using var db = _database.Open(Home);
        _issuer.IssueAccessOnlyAsync(Member, Arg.Any<IEnumerable<Claim>>(), TimeSpan.FromMinutes(15), _ct)
            .Returns((access, _clock.Now.AddTicks(offsetTicks)));

        await Assert.ThrowsAsync<UnauthorizedException>(() => Handler(Grants(db)).Handle(_command, _ct).AsTask());

        Assert.False(await db.ImpersonationGrants.AnyAsync(_ct));
        Assert.Empty(_audit.ReceivedCalls());
        Assert.Empty(LogWrites());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task IssuerOrPersistenceFailureDoesNotProduceASuccessAudit(bool persistence)
    {
        await using var db = _database.Open(Home);
        var failure = new IOException("Injected failure.");
        if (persistence)
            db.SavingChanges += (_, _) => throw failure;
        else
            _issuer.IssueAccessOnlyAsync(Member, Arg.Any<IEnumerable<Claim>>(), TimeSpan.FromMinutes(15), _ct)
                .Returns(Task.FromException<(string, DateTime)>(failure));

        var error = await Assert.ThrowsAsync<IOException>(() => Handler(Grants(db)).Handle(_command, _ct).AsTask());

        Assert.Same(failure, error);
        await using var view = _database.Open(Home);
        Assert.False(await view.ImpersonationGrants.AnyAsync(_ct));
        Assert.Empty(_audit.ReceivedCalls());
        Assert.Empty(LogWrites());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task FailedAuditClosesOnlyTheNewGrantEvenAfterCancellationOrConcurrentRevocation(
        bool cancel, bool revoke)
    {
        await using var db = _database.Open(Home);
        var grants = Grants(db);
        var sibling = await grants.CreateAsync(new CreateGrantInput(Guid.NewGuid().ToString("N"),
            _actor.ToString(), "Operator", Home, Member, "Member Name", Tenant, Reason,
            _clock.Now, _clock.Now.AddMinutes(5), null, null, null), _ct);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_ct);
        Exception failure = cancel ? new OperationCanceledException(request.Token) : new IOException("Audit unavailable.");
        _audit.ReturnsForAll<ValueTask>(_ => FailAfterCommitAsync());

        var error = await Record.ExceptionAsync(() => Handler(grants).Handle(_command, request.Token).AsTask());

        Assert.Same(failure, error);
        await _audit.Received(1).ImpersonationStartedAsync(_actor.ToString(), Home, Member, Tenant,
            "unknown", "unknown", "unknown", Reason, request.Token);
        await using var reader = _database.Open(Home);
        var review = Grants(reader);
        var rows = await review.ListAsync(null, Tenant, _actor.ToString(), 10, _ct);
        Assert.Equal(2, rows.Count);
        Assert.Contains(sibling, rows);
        var saved = Assert.Single(rows, row => row.Jti == _issuedJti);
        Assert.Equal(Reason, saved.Reason);
        Assert.Equal(revoke ? ImpersonationGrantStatus.Revoked : ImpersonationGrantStatus.Ended, saved.Status);
        Assert.Equal(revoke ? "reviewer" : null, saved.RevokedByUserId);
        Assert.Equal(_clock.Now, saved.EndedAtUtc ?? saved.RevokedAtUtc);
        Assert.True(await review.IsRevokedOrEndedAsync(saved.Jti, _ct));
        Assert.False(await review.IsRevokedOrEndedAsync(sibling.Jti, _ct));
        Assert.Empty(LogWrites());

        async ValueTask FailAfterCommitAsync()
        {
            await using var other = _database.Open(Home);
            var active = await other.ImpersonationGrants.AsNoTracking().SingleAsync(row => row.Jti == _issuedJti, _ct);
            Assert.False(active.IsTerminal);
            if (revoke) await Grants(other).RevokeAsync(active.Id, "reviewer", null, "review", _ct);
            if (cancel) await request.CancelAsync();
            throw failure;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnconfirmedCleanupLogsOnlyItsCategoryAndPreservesTheOriginalFailure(bool throws)
    {
        var grants = Substitute.For<IImpersonationGrantService>();
        GrantConfirmation.ReturnCreated(grants);
        var failure = new IOException("Private audit diagnostic.");
        _audit.ReturnsForAll<ValueTask>(_ => ValueTask.FromException(failure));
        if (throws)
            grants.MarkEndedByJtiAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromException<ImpersonationGrantDto?>(new IOException("Private cleanup diagnostic.")));

        var error = await Assert.ThrowsAsync<IOException>(() => Handler(grants).Handle(_command, _ct).AsTask());

        Assert.Same(failure, error);
        await _audit.Received(1).ImpersonationStartedAsync(_actor.ToString(), Home, Member, Tenant,
            "unknown", "unknown", "unknown", Reason, _ct);
        Assert.NotNull(_issuedJti);
        await grants.Received(1).CreateAsync(Arg.Is<CreateGrantInput>(input => input.Jti == _issuedJti), _ct);
        await grants.Received(1).MarkEndedByJtiAsync(_issuedJti,
            Arg.Is<CancellationToken>(ct => ct.CanBeCanceled && ct != _ct));
        AssertSafeLog(LogLevel.Error, "ImpersonationCleanupFailed");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AbsentOrMisboundConfirmationCannotReleaseAccessOrCloseAnotherGrant(bool absent)
    {
        var grants = Substitute.For<IImpersonationGrantService>();
        GrantConfirmation.ReturnCreated(grants, grant =>
            absent ? null! : grant with { ImpersonatedTenantId = "different" });

        await Assert.ThrowsAsync<UnauthorizedException>(() => Handler(grants).Handle(_command, _ct).AsTask());

        await grants.Received(1).CreateAsync(Arg.Any<CreateGrantInput>(), _ct);
        await grants.DidNotReceiveWithAnyArgs().MarkEndedByJtiAsync(default!, _ct);
        Assert.Empty(_audit.ReceivedCalls());
        AssertSafeLog(LogLevel.Error, "ImpersonationCleanupFailed");
    }

    [Fact]
    public async Task APostCommitCacheFailureMustNotLeaveAnActiveUnauditedGrant()
    {
        await using var db = _database.Open(Home);
        var cache = Substitute.For<HybridCache>();
        bool attempted = false;
        cache.When(x => x.SetAsync(Arg.Any<string>(), (byte)0, Arg.Any<HybridCacheEntryOptions>(),
            Arg.Any<IEnumerable<string>?>(), Arg.Any<CancellationToken>()).AsTask()).Do(_ =>
        {
            attempted = true;
            throw new IOException("Injected grant cache failure.");
        });
        var service = new ImpersonationGrantService(db, cache, _clock);
        var error = await Record.ExceptionAsync(() => Handler(service).Handle(_command, _ct).AsTask());

        Assert.True(attempted);
        Assert.NotNull(_issuedJti);
        if (error is null)
        {
            await _audit.Received(1).ImpersonationStartedAsync(_actor.ToString(), Home, Member, Tenant,
                "unknown", "unknown", "unknown", Reason, _ct);
            return;
        }

        Assert.Empty(_audit.ReceivedCalls());
        await using var reader = _database.Open(Home);
        Assert.True(await Grants(reader).IsUnavailableAsync(_issuedJti, null, _ct));
    }

    private StartImpersonationCommandHandler Handler(IImpersonationGrantService grants)
    {
        var user = Substitute.For<ICurrentUser>();
        user.IsAuthenticated().Returns(true);
        user.GetUserId().Returns(_actor);
        user.GetTenant().Returns(Home);
        user.Name.Returns("Operator");
        var request = Substitute.For<IRequestContext>();
        request.ClientId.Returns((string)null!);
        request.IpAddress.Returns((string?)null);
        request.UserAgent.Returns((string?)null);
        return new(_identity, _issuer, _audit, user, request, grants, _clock, _log);
    }

    private ImpersonationGrantService Grants(IdentityDbContext db) =>
        new(db, _services.GetRequiredService<HybridCache>(), _clock);

    private IEnumerable<object?[]> LogWrites() =>
        _log.ReceivedCalls().Where(call => call.GetMethodInfo().Name == nameof(ILogger.Log))
            .Select(call => call.GetArguments());

    private void AssertSafeLog(LogLevel level, string name)
    {
        var entry = Assert.Single(LogWrites());
        Assert.Equal(level, entry[0]);
        Assert.Equal(name, Assert.IsType<EventId>(entry[1]).Name);
        Assert.Null(entry[3]);
        var message = entry[2]?.ToString();
        Assert.NotNull(message);
        Assert.DoesNotContain("synthetic-access", message, StringComparison.Ordinal);
        Assert.DoesNotContain(_issuedJti!, message, StringComparison.Ordinal);
        Assert.DoesNotContain(Reason.Trim(), message, StringComparison.Ordinal);
        Assert.DoesNotContain("Private", message, StringComparison.Ordinal);
    }

    private sealed class Clock : TimeProvider
    {
        internal DateTime Now { get; } = new(2031, 4, 2, 12, 0, 0, DateTimeKind.Utc);
        public override DateTimeOffset GetUtcNow() => new(Now);
    }
}
