using System.Net;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.GetImpersonationGrants;
using GhaylStack.Modules.Identity.Contracts.v1.Impersonation.RevokeImpersonationGrant;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Features.v1.Impersonation.GetImpersonationGrants;
using GhaylStack.Modules.Identity.Features.v1.Impersonation.RevokeImpersonationGrant;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Identity.Tests.Services;

public sealed class ImpersonationGrantPersistenceTests : IAsyncLifetime
{
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private readonly IdentityAcceptanceStore _store = new();
    private readonly TestClock _clock = new();
    private readonly ServiceProvider _services = CreateServices();

    public ValueTask InitializeAsync() => _store.InitializeAsync();

    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await _store.DisposeAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExpiryAtNowDoesNotOverrideAnExplicitTerminalTransition(bool endFirst)
    {
        await using var db = _store.Open();
        var grants = Service(db);
        var input = Input() with { ExpiresAtUtc = _clock.Now };
        var grant = await grants.CreateAsync(input, _ct);
        Assert.Equal(ImpersonationGrantStatus.Expired, grant.Status);
        Assert.Equal(grant, Assert.Single(await grants.ListAsync(ImpersonationGrantStatus.Expired, null, null, 1, _ct)));
        Assert.Empty(await grants.ListAsync(ImpersonationGrantStatus.Active, null, null, 1, _ct));

        _clock.Now = _clock.Now.AddMinutes(1);
        var terminal = endFirst
            ? await grants.MarkEndedByJtiAsync(grant.Jti, _ct)
            : await grants.RevokeAsync(grant.Id, "reviewer", "Reviewer", "finished", _ct);
        var expected = endFirst
            ? grant with { Status = ImpersonationGrantStatus.Ended, EndedAtUtc = _clock.Now }
            : grant with
            {
                Status = ImpersonationGrantStatus.Revoked, RevokedAtUtc = _clock.Now,
                RevokedByUserId = "reviewer", RevokedByUserName = "Reviewer", RevokeReason = "finished"
            };
        Assert.Equal(expected, terminal);
        Assert.Empty(await grants.ListAsync(ImpersonationGrantStatus.Expired, null, null, 1, _ct));
        Assert.Equal(expected, Assert.Single(await grants.ListAsync(expected.Status, null, null, 1, _ct)));

        // Fresh tracker and fault-on-save make duplicate terminal writes detectable.
        _clock.Now = _clock.Now.AddMinutes(1);
        await using var next = _store.Open();
        next.SavingChanges += (_, _) => throw new InvalidOperationException("Second terminal write.");
        var cache = Substitute.For<HybridCache>();
        var retry = new ImpersonationGrantService(next, cache, _clock);
        Assert.Equal(expected, await retry.RevokeAsync(grant.Id, "other", null, "changed", _ct));
        Assert.Equal(expected, await retry.MarkEndedByJtiAsync(grant.Jti, _ct));
        Assert.Equal(expected, await retry.GetByIdAsync(grant.Id, _ct));
        Assert.Empty(next.ChangeTracker.Entries());
        Assert.Empty(cache.ReceivedCalls());
    }

    [Fact]
    public async Task WarmActiveGrantStopsAuthorizingAtItsExactExpiry()
    {
        await using var db = _store.Open();
        var grants = Service(db);
        var grant = await grants.CreateAsync(Input(), _ct);
        _clock.Now = grant.ExpiresAtUtc.AddTicks(-1);
        var before = await grants.IsRevokedOrEndedAsync(grant.Jti, _ct);
        _clock.Now = grant.ExpiresAtUtc;
        var at = await grants.IsRevokedOrEndedAsync(grant.Jti, _ct);
        _clock.Now = grant.ExpiresAtUtc.AddTicks(1);
        var after = await grants.IsRevokedOrEndedAsync(grant.Jti, _ct);
        Assert.Equal((false, true, true), (before, at, after));
    }

    [Fact]
    public async Task CancellationCannotMutateAStoredGrantOrPublishATerminalState()
    {
        await using var db = _store.Open();
        var grants = Service(db);
        var active = await grants.CreateAsync(Input(), _ct);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(_ct);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => grants.CreateAsync(Input(), stop.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => grants.MarkEndedByJtiAsync(active.Jti, stop.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => grants.RevokeAsync(active.Id, "reviewer", null, null, stop.Token));
        Assert.Equal(active, Assert.Single(await grants.ListAsync(null, null, null, 10, _ct)));
        Assert.False(await grants.IsRevokedOrEndedAsync(active.Jti, _ct));
    }

    [Fact]
    public async Task DuplicateJtiDoesNotReplaceARevocationOrBlockAnotherSaveInTheSameScope()
    {
        await using var db = _store.Open();
        var grants = Service(db);
        var input = Input();
        var grant = await grants.CreateAsync(input, _ct);
        var closed = await grants.RevokeAsync(grant.Id, "reviewer", null, null, _ct);
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            grants.CreateAsync(input with { ImpersonatedTenantId = "globex" }, _ct));

        Assert.Equal(closed, await grants.GetByIdAsync(grant.Id, _ct));
        var cache = _services.GetRequiredService<HybridCache>();
        Assert.Equal((byte)1, await cache.GetOrCreateAsync<byte>($"impgrant:{grant.Jti}",
            static _ => throw new InvalidOperationException("Lost cached revocation."), cancellationToken: _ct));
        var sibling = await grants.CreateAsync(Input(), _ct);
        Assert.NotEqual(grant.Id, sibling.Id);
        Assert.Equal(2, await db.ImpersonationGrants.CountAsync(_ct));
        Assert.True(await grants.IsRevokedOrEndedAsync(grant.Jti, _ct));
        Assert.False(await grants.IsRevokedOrEndedAsync(sibling.Jti, _ct));
    }

    [Fact]
    public async Task MissingGrantIsDeniedAndAnExactJtiIsRequiredToEndAnExistingGrant()
    {
        await using var db = _store.Open();
        var grants = Service(db);
        var grant = await grants.CreateAsync(Input() with { Jti = "Acceptance-Id" }, _ct);

        Assert.Null(await grants.MarkEndedByJtiAsync("acceptance-id", _ct));
        Assert.True(await grants.IsRevokedOrEndedAsync("acceptance-id", _ct));
        Assert.False(await grants.IsRevokedOrEndedAsync(grant.Jti, _ct));
        Assert.False(await grants.IsRevokedOrEndedAsync("  ", _ct));
        Assert.True(await grants.IsUnavailableAsync("  ", null, _ct));
        await Assert.ThrowsAsync<ArgumentException>(() => grants.MarkEndedByJtiAsync("  ", _ct));
        await Assert.ThrowsAsync<ArgumentException>(() => grants.RevokeAsync(grant.Id, "  ", null, null, _ct));
        var missing = Guid.NewGuid();
        Assert.Null(await grants.GetByIdAsync(missing, _ct));
        var error = await Assert.ThrowsAsync<NotFoundException>(() => grants.RevokeAsync(missing, "owner", null, null, _ct));
        Assert.Equal("Identity.ImpersonationGrantNotFound", error.MessageKey);
        Assert.Equal(grant, await grants.GetByIdAsync(grant.Id, _ct));
    }

    [Fact]
    public async Task EndAndRevokeSelectDifferentRowsWhenOneTokenIdMatchesAnotherGrantId()
    {
        await using var db = _store.Open();
        var grants = Service(db);
        var first = await grants.CreateAsync(Input(), _ct);
        var second = await grants.CreateAsync(Input() with { Jti = first.Id.ToString("D") }, _ct);
        await using var transaction = await db.Database.BeginTransactionAsync(_ct);

        var ended = await grants.MarkEndedByJtiAsync(second.Jti, _ct);
        Assert.NotNull(ended);
        Assert.Equal(second.Id, ended.Id);
        Assert.Equal(ImpersonationGrantStatus.Ended, ended.Status);
        Assert.Equal(first, await grants.GetByIdAsync(first.Id, _ct));
        var revoked = await grants.RevokeAsync(first.Id, "reviewer", null, "review", _ct);
        Assert.Equal(first.Jti, revoked.Jti);
        Assert.Equal(ImpersonationGrantStatus.Revoked, revoked.Status);
        Assert.Same(transaction, db.Database.CurrentTransaction);
        await transaction.CommitAsync(_ct);

        await using var reader = _store.Open();
        Assert.Equal(ended, await Service(reader).GetByIdAsync(second.Id, _ct));
        Assert.Equal(revoked, await Service(reader).GetByIdAsync(first.Id, _ct));
    }

    [Fact]
    public async Task DirectGrantWritesRejectOversizedReasonsBeforeMutation()
    {
        await using var db = _store.Open();
        var grants = Service(db);
        var active = await grants.CreateAsync(Input(), _ct);
        var tooLong = new string('a', 501);
        var create = await Assert.ThrowsAsync<CustomException>(() => grants.CreateAsync(Input() with { Reason = tooLong }, _ct));
        var revoke = await Assert.ThrowsAsync<CustomException>(() => grants.RevokeAsync(active.Id, "reviewer", null, tooLong, _ct));
        Assert.Equal("Validation.ReasonMaxLength", create.MessageKey);
        Assert.Equal("Validation.ReasonMaxLength", revoke.MessageKey);
        Assert.Equal(active, Assert.Single(await grants.ListAsync(null, null, null, 10, _ct)));
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task TenantScopeIsAppliedBeforeListingOrRevokingGlobalGrants()
    {
        await using var db = _store.Open();
        var grants = Service(db);
        var local = await grants.CreateAsync(Input(), _ct);
        var foreign = await grants.CreateAsync(Input() with { ImpersonatedTenantId = "globex" }, _ct);
        var caller = Substitute.For<ICurrentUser>();
        var reviewer = Guid.NewGuid();
        caller.IsAuthenticated().Returns(true);
        caller.GetUserId().Returns(reviewer);
        caller.GetTenant().Returns("acme");
        var audit = Substitute.For<ISecurityAudit>();
        var query = new GetImpersonationGrantsQueryHandler(grants, caller);
        var revoke = new RevokeImpersonationGrantCommandHandler(grants, caller, audit,
            Substitute.For<IRequestContext>(), NullLogger<RevokeImpersonationGrantCommandHandler>.Instance);
        var filter = new GetImpersonationGrantsQuery(ImpersonatedTenantId: "globex");
        Assert.Equal(local, Assert.Single(await query.Handle(filter, _ct)));

        foreach (var id in new[] { foreign.Id, Guid.NewGuid() })
        {
            var refusal = await Assert.ThrowsAsync<NotFoundException>(() =>
                revoke.Handle(new RevokeImpersonationGrantCommand(id, null), _ct).AsTask());
            Assert.Equal(HttpStatusCode.NotFound, refusal.StatusCode);
            Assert.Equal("Identity.ImpersonationGrantNotFound", refusal.MessageKey);
            Assert.Empty(refusal.MessageArgs);
        }

        Assert.Empty(audit.ReceivedCalls());
        Assert.Equal(foreign, await grants.GetByIdAsync(foreign.Id, _ct));
        var revoked = await revoke.Handle(new RevokeImpersonationGrantCommand(local.Id, "done"), _ct);
        Assert.Equal(ImpersonationGrantStatus.Revoked, revoked.Status);
        Assert.Equal(reviewer.ToString(), revoked.RevokedByUserId);
        await audit.Received(1).ImpersonationEndedAsync(local.ActorUserId, local.ActorTenantId,
            local.ImpersonatedUserId, local.ImpersonatedTenantId, Arg.Any<string>(), _ct);
        caller.GetTenant().Returns(MultitenancyConstants.Root.Id);
        Assert.Equal(foreign, Assert.Single(await query.Handle(filter, _ct)));
        var rootResult = await revoke.Handle(new RevokeImpersonationGrantCommand(foreign.Id, null), _ct);
        Assert.Equal(ImpersonationGrantStatus.Revoked, rootResult.Status);
    }

    [Theory]
    [InlineData(500, true)]
    [InlineData(501, false)]
    [InlineData(512, false)]
    [InlineData(513, false)]
    public async Task RevokeReasonIsValidatedAgainstThePersistenceLimitBeforeWriting(int length, bool allowed)
    {
        await using var db = _store.Open();
        var mapping = db.Model.FindEntityType(typeof(ImpersonationGrant))!;
        Assert.Equal(500, mapping.FindProperty(nameof(ImpersonationGrant.RevokeReason))!.GetMaxLength());
        var validator = new RevokeImpersonationGrantCommandValidator();
        var command = new RevokeImpersonationGrantCommand(Guid.NewGuid(), new string('a', length));
        var result = await validator.ValidateAsync(command, _ct);
        Assert.Equal(allowed, result.IsValid);
        if (!allowed)
        {
            Assert.Equal(nameof(command.Reason), Assert.Single(result.Errors).PropertyName);
        }
    }

    private CreateGrantInput Input() => new(Guid.NewGuid().ToString("N"),
        "actor", null, MultitenancyConstants.Root.Id, "member", null, "acme", "review",
        _clock.Now.AddMinutes(-5), _clock.Now.AddMinutes(5), null, null, null);

    private ImpersonationGrantService Service(IdentityDbContext db) =>
        new(db, _services.GetRequiredService<HybridCache>(), _clock);

    private static ServiceProvider CreateServices()
    {
        var services = new ServiceCollection().AddLogging();
        services.AddHybridCache();
        return services.BuildServiceProvider(validateScopes: true);
    }

    private sealed class TestClock : TimeProvider
    {
        internal DateTime Now { get; set; } = new(2030, 2, 3, 12, 0, 0, DateTimeKind.Utc);
        public override DateTimeOffset GetUtcNow() => new(Now);
    }
}
