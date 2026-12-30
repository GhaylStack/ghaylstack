using System.Security.Claims;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Identity.Services;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace Identity.Tests.Authorization;

// Resolve fixture members before global namespaces chosen by template users.
using static global::Identity.Tests.Authorization.FileGrantIdentityFixture;

public sealed class FileGrantIdentityTests : IAsyncLifetime
{
    private const string TenantView = "Permissions.Tenants.View";
    private readonly FileGrantIdentityFixture fixture = new();

    public ValueTask InitializeAsync() => fixture.InitializeAsync();
    public ValueTask DisposeAsync() => fixture.DisposeAsync();

    [Fact]
    public async Task G1_OrdinaryGrantAuthenticatesOnlyTheHomeAccountAndRedactsItsDisplay()
    {
        await using var validator = fixture.Open(inMemory: true);
        await validator.AddCatalogEntryAsync(Tenant(Local));
        validator.Browser = ConflictingBrowser(fixture.ActorId);
        var subject = fixture.Ordinary;
        Assert.Equal("FileGrantSubject", subject.ToString());
        AssertPrincipal(await validator.ValidateAsync(subject), subject);
    }

    [Fact]
    public void G2_RegistrationRequiresAServiceCollection()
    {
        var error = Assert.Throws<ArgumentNullException>(() => FileGrantIdentityExtensions.AddFileGrantIdentity(null!));
        Assert.Equal("services", error.ParamName);
    }

    [Fact]
    public async Task G2_InvalidScopeAndAccountIdentifiersAreRejectedBeforeReadingAnyTenant()
    {
        await using var validator = fixture.Open();
        var valid = fixture.Ordinary;
        await ExpectBeforeCatalogAsync(validator, valid,
        [
            null!,
            valid with { TenantId = " " },
            valid with { HomeTenantId = " " },
            valid with { HomeTenantId = Other },
            valid with { SubjectId = Guid.Empty.ToString("D") },
            valid with { SubjectId = valid.SubjectId.ToUpperInvariant() },
            valid with { SubjectId = Guid.Parse(valid.SubjectId).ToString("N") },
            valid with { SubjectId = $" {valid.SubjectId}" }
        ]);
    }

    [Fact]
    public async Task G2_SessionIdentifiersMustAlreadyBeInCanonicalForm()
    {
        await fixture.AddSessionAsync(fixture.SessionId, fixture.SubjectId);
        await using var validator = fixture.Open();
        var valid = fixture.Ordinary with { SessionId = fixture.SessionId };
        await ExpectBeforeCatalogAsync(validator, valid,
        [
            valid with { SessionId = Guid.Empty.ToString("D") },
            valid with { SessionId = fixture.SessionId.ToUpperInvariant() },
            valid with { SessionId = Guid.Parse(fixture.SessionId).ToString("N") },
            valid with { SessionId = $"{fixture.SessionId} " }
        ]);
    }

    [Fact]
    public async Task G3_MalformedImpersonationCannotUseTheGrantOrFallBackToAnActiveSession()
    {
        await fixture.AddUserAsync(Local, fixture.ActorId);
        await fixture.AddSessionAsync(fixture.SessionId, fixture.SubjectId);
        var valid = fixture.Impersonated;
        await using (var seed = fixture.Open())
        {
            await seed.CreateGrantAsync(valid);
            AssertPrincipal(await seed.ValidateAsync(valid), valid);
        }

        await using var validator = fixture.Open();
        var resolutions = fixture.GrantResolutions;
        FileGrantSubject[] malformed =
        [
            valid with { ActorId = null },
            valid with { ActorTenantId = null },
            valid with { GrantId = null },
            valid with { GrantId = " " },
            valid with { ActorId = "invalid" },
            valid with { ActorId = fixture.SubjectId },
            valid with { ActorTenantId = Other },
            valid with { SessionId = fixture.SessionId }
        ];
        foreach (var subject in malformed)
            Assert.Null(await validator.ValidateAsync(subject));
        Assert.Equal(resolutions, fixture.GrantResolutions);
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        Assert.True(fixture.GrantResolutions > resolutions);
    }

    [Fact]
    public async Task G4_ExactExpiryAndInvalidSelectionsShortCircuitBeforeTheCatalog()
    {
        await using var validator = fixture.Open();
        var valid = fixture.Ordinary;
        await ExpectBeforeCatalogAsync(validator, valid, [valid with { ExpiresAt = Now }]);
        var lookups = fixture.Store.Lookups;
        validator.Select(null);
        Assert.Null(await validator.ValidateAsync(valid));
        validator.Select(Tenant(Local, active: false));
        Assert.Null(await validator.ValidateAsync(valid));
        validator.Select(Tenant(Local.ToUpperInvariant()));
        Assert.Null(await validator.ValidateAsync(valid));
        Assert.Equal(lookups, fixture.Store.Lookups);
        validator.Select(Tenant(Local));
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
    }

    [Fact]
    public async Task G4_AnApprovalArrivingAtExpiryIsTooLate()
    {
        var rootId = NewId();
        await fixture.AddUserAsync(Root, rootId);
        await using var validator = fixture.Open();
        var valid = fixture.Ordinary with { HomeTenantId = Root, SubjectId = rootId };
        fixture.Permissions.Check = () =>
        {
            fixture.Time.Instant = valid.ExpiresAt;
            return true;
        };
        Assert.Null(await validator.ValidateAsync(valid));
        Assert.Single(fixture.Permissions.Calls);
        fixture.Time.Instant = Now;
        fixture.Permissions.Check = () => true;
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
    }

    [Fact]
    public async Task G4_AValidatedBindingDoesNotExtendTheSubjectsLifetime()
    {
        var valid = fixture.Impersonated;
        await fixture.AddUserAsync(Local, fixture.ActorId);
        await using var validator = fixture.Open();
        await validator.CreateGrantAsync(valid);
        bool? grantWasUnavailable = null;
        fixture.OnGrantChecked = unavailable =>
        {
            grantWasUnavailable = unavailable;
            fixture.Time.Instant = valid.ExpiresAt;
        };
        Assert.Null(await validator.ValidateAsync(valid));
        Assert.False(grantWasUnavailable);
        fixture.Time.Instant = Now;
        fixture.OnGrantChecked = null;
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(2, false)]
    public async Task G5_ExactlyOneAuthoritativeStoreIsRequired(int authorities, bool cache)
    {
        var valid = fixture.Ordinary;
        await using (var invalid = fixture.Open(authorities: authorities, cache: cache))
        {
            if (cache)
                await invalid.AddCatalogEntryAsync(Tenant(Local));
            Assert.Null(await invalid.ValidateAsync(valid));
        }
        await using var validator = fixture.Open(cache: cache);
        if (cache)
            await validator.AddCatalogEntryAsync(Tenant(Local));
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task G5_AWarmCacheCannotOverrideInactiveAuthoritativeData(bool cacheFirst)
    {
        await using var validator = fixture.Open(cache: true, cacheFirst: cacheFirst);
        await validator.AddCatalogEntryAsync(Tenant(Local));
        var valid = fixture.Ordinary;
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        fixture.Store.Entries[Local] = Tenant(Local, active: false);
        Assert.Null(await validator.ValidateAsync(valid));
        fixture.Store.Entries[Local] = Tenant(Local);
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
    }

    [Fact]
    public async Task G6_MissingInactiveMisdirectedAndMismatchedCatalogEntriesCannotOpenAccountStorage()
    {
        await using var validator = fixture.Open();
        var valid = fixture.Ordinary;
        fixture.Store.Entries.Remove(Local);
        Assert.Null(await validator.ValidateAsync(valid));
        fixture.Store.Entries[Local] = Tenant(Local, active: false);
        Assert.Null(await validator.ValidateAsync(valid));
        fixture.Store.Entries[Local] = Tenant(Other);
        Assert.Null(await validator.ValidateAsync(valid));
        fixture.Store.Entries[Local] = Tenant(Local, connection: "mismatch");
        Assert.Null(await validator.ValidateAsync(valid));
        Assert.Equal(0, fixture.AccountOpens);
        fixture.Store.Entries[Local] = Tenant(Local);
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        Assert.True(fixture.AccountOpens > 0);
    }

    [Fact]
    public async Task G6_TheDefaultSubscriptionIncludesItsFinalInstant()
    {
        await using var validator = fixture.Open();
        var valid = fixture.Ordinary;
        fixture.Store.Entries[Local] = Tenant(Local, deadline: Now.UtcDateTime.AddTicks(-1));
        Assert.Null(await validator.ValidateAsync(valid));
        fixture.Store.Entries[Local] = Tenant(Local, deadline: Now.UtcDateTime);
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
    }

    [Fact]
    public async Task G6_CustomPolicyUsesTheCatalogTenantAndTheCurrentUtcInstant()
    {
        var allow = false;
        var calls = new List<(AppTenantInfo Tenant, DateTime Instant)>();
        await using var validator = fixture.Open((tenant, instant) =>
        {
            calls.Add((tenant, instant));
            return allow;
        });
        var valid = fixture.Ordinary;
        var current = fixture.Store.Entries[Local];
        Assert.Null(await validator.ValidateAsync(valid));
        Assert.Same(current, Assert.Single(calls).Tenant);
        var expired = Tenant(Local, deadline: Now.UtcDateTime.AddDays(-1));
        fixture.Store.Entries[Local] = expired;
        allow = true;
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        Assert.Equal(2, calls.Count);
        Assert.Same(expired, calls[1].Tenant);
        Assert.All(calls, call =>
        {
            Assert.Equal(DateTimeKind.Utc, call.Instant.Kind);
            Assert.Equal(Now.UtcDateTime, call.Instant);
        });
    }

    [Fact]
    public async Task G6_RootBypassesAnExpiredSubscriptionButStillRequiresAnActiveTenant()
    {
        var rootId = NewId();
        await fixture.AddUserAsync(Root, rootId);
        await using var validator = fixture.Open();
        validator.Select(Tenant(Root));
        var root = fixture.Ordinary with { TenantId = Root, HomeTenantId = Root, SubjectId = rootId };
        var expired = Now.UtcDateTime.AddDays(-1);
        fixture.Store.Entries[Root] = Tenant(Root, active: false, deadline: expired);
        Assert.Null(await validator.ValidateAsync(root));
        fixture.Store.Entries[Root] = Tenant(Root, deadline: expired);
        AssertPrincipal(await validator.ValidateAsync(root), root);
    }

    [Fact]
    public async Task G7_AForeignAccountDoesNotSatisfyTheLocalLookup()
    {
        var foreignId = NewId();
        await fixture.AddUserAsync(Other, foreignId);
        await using var validator = fixture.Open();
        var valid = fixture.Ordinary;
        Assert.Null(await validator.ValidateAsync(valid with { SubjectId = NewId() }));
        Assert.Null(await validator.ValidateAsync(valid with { SubjectId = foreignId }));
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
    }

    [Fact]
    public async Task G7_EveryDownloadSeesThePersistedAccountState()
    {
        var valid = fixture.Ordinary;
        await using var validator = fixture.Open();
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        await fixture.EditUserAsync(Local, fixture.SubjectId, user => user.IsActive = false);
        Assert.Null(await validator.ValidateAsync(valid));
        await fixture.EditUserAsync(Local, fixture.SubjectId, user => user.IsActive = true);
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        await fixture.EditUserAsync(Local, fixture.SubjectId, user => user.EmailConfirmed = false);
        Assert.Null(await validator.ValidateAsync(valid));
        await fixture.EditUserAsync(Local, fixture.SubjectId, user => user.EmailConfirmed = true);
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
    }

    [Fact]
    public async Task G7_LockoutIsEffectiveOnlyWhileEnabledAndStrictlyInTheFuture()
    {
        var valid = fixture.Ordinary;
        await using var validator = fixture.Open();
        await fixture.EditUserAsync(Local, fixture.SubjectId, user =>
        {
            user.LockoutEnabled = true;
            user.LockoutEnd = Now;
        });
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        await fixture.EditUserAsync(Local, fixture.SubjectId, user => user.LockoutEnd = Now.AddMinutes(1));
        Assert.Null(await validator.ValidateAsync(valid));
        await fixture.EditUserAsync(Local, fixture.SubjectId, user => user.LockoutEnabled = false);
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
    }

    [Fact]
    public async Task G8_OnlyTheCurrentOwnersActiveSessionAddsASessionClaim()
    {
        await fixture.AddUserAsync(Local, fixture.ActorId);
        var revoked = NewId();
        var expired = NewId();
        var unrelated = NewId();
        await fixture.AddSessionAsync(fixture.SessionId, fixture.SubjectId);
        await fixture.AddSessionAsync(revoked, fixture.SubjectId, revoked: true);
        await fixture.AddSessionAsync(expired, fixture.SubjectId, expired: true);
        await fixture.AddSessionAsync(unrelated, fixture.ActorId);
        await using var validator = fixture.Open();
        var valid = fixture.Ordinary with { SessionId = fixture.SessionId };
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        foreach (var id in new[] { revoked, expired, unrelated, NewId() })
            Assert.Null(await validator.ValidateAsync(valid with { SessionId = id }));
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
    }

    [Fact]
    public async Task G9_OnlyTheRootAccountsFreshPermissionCanAuthorizeACrossTenantDownload()
    {
        var rootId = NewId();
        await fixture.AddUserAsync(Root, rootId);
        await using var validator = fixture.Open();
        var valid = fixture.Ordinary with { HomeTenantId = Root, SubjectId = rootId };
        validator.Browser = ConflictingBrowser(fixture.SubjectId);

        var permissions = fixture.Permissions;
        permissions.Check = () => true;
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        permissions.Check = () => false;
        Assert.Null(await validator.ValidateAsync(valid));
        permissions.Check = () => throw new InvalidOperationException();
        Assert.Null(await validator.ValidateAsync(valid));
        permissions.Check = () => true;
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        Assert.Equal(4, permissions.Calls.Count);
        Assert.All(permissions.Calls, call =>
        {
            Assert.Equal(Root, call.Tenant);
            Assert.True(rootId == call.UserId);
            Assert.Equal(TenantView, call.Permission);
            Assert.Null(call.Request);
        });
        Assert.Equal(Local, validator.Selected?.Id);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task G10_TheGrantBindsTheActorAndTargetToTheirAccountTenants(bool rootActor, bool rootTarget)
    {
        var actorTenant = rootActor ? Root : Local;
        await fixture.AddUserAsync(actorTenant, fixture.ActorId);
        var subject = fixture.Impersonated with { ActorTenantId = actorTenant };
        if (rootTarget)
        {
            var rootId = NewId();
            await fixture.AddUserAsync(Root, rootId);
            fixture.Permissions.Check = () => true;
            subject = subject with { SubjectId = rootId, HomeTenantId = Root };
        }

        await using var validator = fixture.Open();
        await validator.CreateGrantAsync(subject);
        AssertPrincipal(await validator.ValidateAsync(subject), subject);
        var check = Assert.Single(fixture.GrantChecks);
        Assert.True(check.Id == fixture.GrantId);
        Assert.True(check.Binding.ActorUserId == fixture.ActorId);
        Assert.Equal(actorTenant, check.Binding.ActorTenantId);
        Assert.True(check.Binding.TargetUserId == subject.SubjectId);
        Assert.Equal(subject.HomeTenantId, check.Binding.TargetTenantId);
    }

    [Fact]
    public async Task G11_InvalidActorsCannotReachGrantValidationEvenAfterAPriorSuccess()
    {
        var valid = fixture.Impersonated with { ActorTenantId = Root };
        await using var validator = fixture.Open();
        await validator.CreateGrantAsync(valid);
        Assert.Null(await validator.ValidateAsync(valid));
        Assert.Empty(fixture.GrantChecks);
        var foreignActor = NewId();
        await fixture.AddUserAsync(Other, foreignActor);
        Assert.Null(await validator.ValidateAsync(valid with { ActorId = foreignActor }));
        Assert.Empty(fixture.GrantChecks);
        await fixture.AddUserAsync(Root, fixture.ActorId);
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        Assert.Single(fixture.GrantChecks);

        await fixture.EditUserAsync(Root, fixture.ActorId, actor => actor.IsActive = false);
        Assert.Null(await validator.ValidateAsync(valid));
        await fixture.EditUserAsync(Root, fixture.ActorId, actor =>
        {
            actor.IsActive = true;
            actor.LockoutEnabled = true;
            actor.LockoutEnd = Now.AddHours(1);
        });
        Assert.Null(await validator.ValidateAsync(valid));
        await fixture.EditUserAsync(Root, fixture.ActorId, actor => actor.LockoutEnd = null);
        fixture.Store.Entries.Remove(Root);
        Assert.Null(await validator.ValidateAsync(valid));
        Assert.Single(fixture.GrantChecks);

        fixture.Store.Entries[Root] = Tenant(Root);
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        Assert.Equal(2, fixture.GrantChecks.Count);
    }

    [Fact]
    public async Task G11_AnActiveGrantIsSpecificToBothAccountsAndItsEndIsImmediatelyEffective()
    {
        await fixture.AddUserAsync(Local, fixture.ActorId);
        var otherId = NewId();
        await fixture.AddUserAsync(Local, otherId);
        var valid = fixture.Impersonated;
        await using var validator = fixture.Open();
        await validator.CreateGrantAsync(valid);
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        Assert.Null(await validator.ValidateAsync(valid with { GrantId = NewId() }));
        Assert.Null(await validator.ValidateAsync(valid with { ActorId = otherId }));
        Assert.Null(await validator.ValidateAsync(valid with { SubjectId = otherId }));
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        await validator.EndGrantAsync(fixture.GrantId);
        Assert.Null(await validator.ValidateAsync(valid));
        Assert.Equal(6, fixture.GrantChecks.Count);
        AssertPrincipal(await validator.ValidateAsync(fixture.Ordinary), fixture.Ordinary);
    }

    [Fact]
    public async Task G11_StatusAloneDoesNotEstablishABinding()
    {
        await fixture.AddUserAsync(Local, fixture.ActorId);
        var valid = fixture.Impersonated;
        await using (var validator = fixture.Open())
        {
            await validator.CreateGrantAsync(valid);
            AssertPrincipal(await validator.ValidateAsync(valid), valid);
        }

        await using (var status = fixture.Open(statusOnly: true))
        {
            var before = fixture.GrantResolutions;
            Assert.Null(await status.ValidateAsync(valid));
            Assert.True(fixture.GrantResolutions > before);
        }

        await using var restored = fixture.Open();
        AssertPrincipal(await restored.ValidateAsync(valid), valid);
    }

    [Fact]
    public async Task G12_CatalogAndPolicyFailuresDenyAccessWithoutMutatingTheAccount()
    {
        var before = await fixture.ReadAccountStateAsync();
        var valid = fixture.Ordinary;
        var policyFails = false;
        await using var validator = fixture.Open((_, _) =>
            policyFails ? throw new InvalidOperationException() : true);
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        fixture.Store.OnLookup = () => throw new InvalidOperationException();
        Assert.Null(await validator.ValidateAsync(valid));
        fixture.Store.OnLookup = () => throw new OperationCanceledException();
        Assert.Null(await validator.ValidateAsync(valid));
        fixture.Store.OnLookup = null;
        policyFails = true;
        Assert.Null(await validator.ValidateAsync(valid));
        policyFails = false;
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        AssertAccountUnchanged(before, await fixture.ReadAccountStateAsync());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task G12_CallerCancellationWinsOverInvalidInputOrCatalogFailure(bool preCancelled, bool failLookup)
    {
        var before = await fixture.ReadAccountStateAsync();
        var valid = fixture.Ordinary;
        await using var validator = fixture.Open();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Token);
        if (preCancelled)
            await caller.CancelAsync();
        else
            fixture.Store.OnLookup = () =>
            {
                caller.Cancel();
                if (failLookup)
                    throw new InvalidOperationException();
            };

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => validator.ValidateAsync(preCancelled ? null! : valid, caller.Token));
        Assert.Equal(caller.Token, error.CancellationToken);
        Assert.Equal(preCancelled ? 0 : 1, fixture.Store.Lookups);
        fixture.Store.OnLookup = null;
        AssertPrincipal(await validator.ValidateAsync(valid), valid);
        AssertAccountUnchanged(before, await fixture.ReadAccountStateAsync());
    }

    private async Task ExpectBeforeCatalogAsync(Validator validator, FileGrantSubject control,
        FileGrantSubject[] denied)
    {
        AssertPrincipal(await validator.ValidateAsync(control).ConfigureAwait(true), control);
        var lookups = fixture.Store.Lookups;
        Assert.True(lookups > 0);
        foreach (var subject in denied)
            Assert.Null(await validator.ValidateAsync(subject).ConfigureAwait(true));
        Assert.Equal(lookups, fixture.Store.Lookups);
        AssertPrincipal(await validator.ValidateAsync(control).ConfigureAwait(true), control);
    }

    private static void AssertAccountUnchanged(Dictionary<string, object?> before, Dictionary<string, object?> after)
    {
        Assert.Equal(before.Count, after.Count);
        foreach (var (key, value) in before)
            Assert.True(after.TryGetValue(key, out var latest) && Equals(value, latest), key);
    }

    private static DefaultHttpContext ConflictingBrowser(string userId) => new()
    {
        User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, userId),
            new Claim("tenant", Local),
            new Claim("permission", TenantView),
            new Claim(ClaimTypes.Role, "Admin")
        ], "Browser"))
    };

    private static void AssertPrincipal(ClaimsPrincipal? principal, FileGrantSubject subject)
    {
        Assert.NotNull(principal);
        var identity = Assert.Single(principal.Identities);
        Assert.True(identity.IsAuthenticated);
        Assert.Equal("FileGrant", identity.AuthenticationType);
        var expected = new Dictionary<string, string>
        {
            [ClaimTypes.NameIdentifier] = subject.SubjectId,
            ["tenant"] = subject.HomeTenantId
        };
        if (subject.SessionId is { } session)
            expected.Add("ghayl_session_id", session);
        if (subject.ActorId is { } actor)
        {
            expected.Add("act_sub", actor);
            expected.Add("act_tenant", subject.ActorTenantId!);
            expected.Add("jti", subject.GrantId!);
        }
        foreach (var claim in identity.Claims)
        {
            Assert.True(expected.Remove(claim.Type, out var value));
            Assert.True(value == claim.Value);
        }
        Assert.Empty(expected.Keys);
    }
}
