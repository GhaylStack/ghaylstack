using System.Linq.Expressions;
using System.Security.Claims;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Modules.Identity.Contracts.Events;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using NSubstitute;
using Xunit;

namespace Identity.Tests.Services;

public sealed class UserRegistrationBoundaryTests : IAsyncLifetime
{
    private const string Address = "member@example.invalid";
    private const string Origin = "https://accounts.example.invalid";
    private const string Given = "Sample";
    private const string Family = "Member";
    private const string Login = "member-login";
    private const string ExternalFailure = "Identity.FailedToCreateUserFromPrincipal";
    private const string LocalFailure = "Identity.UnableToRegisterUser";
    private const string ManagerDetail = "synthetic manager detail";
    private readonly string _password = $"Test-{Guid.NewGuid():N}";
    private readonly ScopedAccountStore _store = new("acme");
    private readonly UserManager<GhaylUser> _manager = RegistrationBoundaryChecks.NewManager();
    private readonly IJobService _jobs = Substitute.For<IJobService>();
    private readonly IMailService _mail = Substitute.For<IMailService>();
    private readonly IOutboxStore _outbox = Substitute.For<IOutboxStore>();
    private readonly ServiceProvider _services = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
    private IdentityDbContext Db => _store.Database;
    private UserRegistrationService Service => CreateService(Db);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _store.InitializeAsync().ConfigureAwait(false);
        await _store.BindAsync(_manager).ConfigureAwait(false);
        _manager.CreateAsync(Arg.Any<GhaylUser>()).Returns(call => WriteAsync(call.Arg<GhaylUser>()));
        _manager.CreateAsync(Arg.Any<GhaylUser>(), Arg.Any<string>()).Returns(call => WriteAsync(call.Arg<GhaylUser>()));
        _manager.AddToRoleAsync(Arg.Any<GhaylUser>(), Arg.Any<string>()).Returns(IdentityResult.Success);
        _manager.GenerateEmailConfirmationTokenAsync(Arg.Any<GhaylUser>()).Returns("synthetic registration token");
        _outbox.AddAsync(Arg.Any<IIntegrationEvent>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _jobs.Enqueue(Arg.Any<string>(), Arg.Any<Expression<Func<Task>>>()).Returns("synthetic-job");
    }

    public async ValueTask DisposeAsync()
    {
        _manager.Dispose();
        await _services.DisposeAsync().ConfigureAwait(false);
        await _store.DisposeAsync().ConfigureAwait(false);
    }

    [Theory]
    [InlineData("null-password")]
    [InlineData("both-null")]
    [InlineData("null-confirmation")]
    [InlineData("case-only")]
    [InlineData("blank-email")]
    public async Task RegistrationRejectsInvalidInputBeforeCreation(string variant)
    {
        var password = variant is "null-password" or "both-null" ? null : _password;
        var confirmation = variant switch
        {
            "null-confirmation" or "both-null" => null,
            "case-only" => _password.ToUpperInvariant(),
            _ => _password
        };
        var email = variant == "blank-email" ? "  " : Address;

        await RegistrationBoundaryChecks.ErrorAsync(
            () => Service.RegisterAsync(Given, Family, email, Login, password!, confirmation!, "", Origin, Ct),
            variant == "blank-email" ? LocalFailure : "Identity.PasswordsDoNotMatch");

        await AssertNoCreationAsync();
    }

    [Fact]
    public async Task MissingPrincipalFailsBeforeCreation()
    {
        await Assert.ThrowsAsync<ArgumentNullException>("principal", () => Service.GetOrCreateFromPrincipalAsync(null!, Ct));
        await AssertNoCreationAsync();
    }

    [Theory]
    [InlineData("unauthenticated")]
    [InlineData("conflicting")]
    [InlineData("malformed")]
    public async Task ExternalRegistrationRequiresAuthenticatedPrimaryWithConsistentVerification(string variant)
    {
        var claims = Profile();
        if (variant != "unauthenticated")
        {
            claims.Add(new Claim("email_verified", variant == "conflicting" ? "false" : "not-a-boolean"));
        }
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, variant == "unauthenticated" ? null : "synthetic"));
        principal.AddIdentity(new ClaimsIdentity(Profile(), "secondary"));

        var error = await Assert.ThrowsAsync<UnauthorizedException>(() => Service.GetOrCreateFromPrincipalAsync(principal, Ct));

        RegistrationBoundaryChecks.Descriptor(error, 401, ExternalFailure);
        await AssertNoCreationAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExternalRegistrationValidatesEveryTenantClaim(bool validFirst)
    {
        var claims = Profile();
        claims.Add(new Claim("tenant", validFirst ? "acme" : "other"));
        claims.Add(new Claim("tenant", validFirst ? "other" : "acme"));

        await RegistrationBoundaryChecks.InvalidTenantAsync(() => Service.GetOrCreateFromPrincipalAsync(Principal(claims), Ct));
        await AssertNoCreationAsync();
    }

    [Fact]
    public async Task ExternalRegistrationDoesNotBorrowSecondaryEmail()
    {
        var primary = Profile();
        primary.RemoveAll(c => c.Type == ClaimTypes.Email);
        var subject = Principal(primary);
        subject.AddIdentity(new ClaimsIdentity(Profile(), "secondary"));

        await RegistrationBoundaryChecks.ErrorAsync(
            () => Service.GetOrCreateFromPrincipalAsync(subject, Ct), "Identity.EmailClaimRequired");
        await AssertNoCreationAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NormalizedEmailMatchesOnlyInCurrentTenant(bool foreign)
    {
        var known = new GhaylUser
        {
            Id = "already-present",
            Email = Address.ToUpperInvariant(),
            NormalizedEmail = Address.ToUpperInvariant(),
            UserName = "known",
            NormalizedUserName = "KNOWN",
            IsActive = true,
            EmailConfirmed = true
        };
        await using var other = _store.OpenOtherTenant();
        var owner = foreign ? other : Db;
        owner.Users.Add(known);
        await owner.SaveChangesAsync(Ct);
        Db.Groups.Add(Group.Create("Newcomers", isDefault: true));
        await Db.SaveChangesAsync(Ct);

        var result = await Service.GetOrCreateFromPrincipalAsync(Principal(Profile()), Ct);

        var local = await Db.Users.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(local.Id, result);
        if (foreign)
        {
            Assert.NotEqual(known.Id, result);
            Assert.Equal(known.Id, (await other.Users.AsNoTracking().SingleAsync(Ct)).Id);
            Assert.Equal(Address, local.Email);
            await AssertCreatedOnceAsync(true);
            AssertRegistrationEvent(local, true);
        }
        else
        {
            Assert.Equal(known.Id, result);
            await AssertNoCreationAsync(existingAccount: true);
        }
        Assert.Empty(_jobs.ReceivedCalls());
        Assert.Empty(_mail.ReceivedCalls());
    }

    [Theory]
    [InlineData("standard")]
    [InlineData("alternative")]
    [InlineData("local-part")]
    public async Task ExternalProfileUsesFirstNonblankClaimOfEachKind(string variant)
    {
        var standard = variant == "standard";
        var claims = new List<Claim>
        {
            new(ClaimTypes.Email, standard ? Address : " "),
            new(ClaimTypes.GivenName, standard ? Given : " "),
            new(ClaimTypes.Surname, standard ? Family : " "),
            new(ClaimTypes.Name, standard ? Login : " "),
            new("email", standard ? "alternate@example.invalid" : Address),
            new("given_name", standard ? "Alternative" : Given),
            new("family_name", standard ? "Surname" : Family),
            new("email_verified", "true")
        };
        if (variant == "local-part")
        {
            claims.RemoveAll(c => c.Type == ClaimTypes.Name);
        }
        else
        {
            claims.Add(new Claim("preferred_username", standard ? "alternate-login" : Login));
        }

        var id = await Service.GetOrCreateFromPrincipalAsync(Principal(claims), Ct);

        var account = await Db.Users.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(id, account.Id);
        Assert.Equal(Address, account.Email);
        Assert.Equal(Given, account.FirstName);
        Assert.Equal(Family, account.LastName);
        Assert.Equal(variant == "local-part" ? "member" : Login, account.UserName);
        Assert.True(account.IsActive);
        Assert.True(account.EmailConfirmed);
        Assert.False(account.PhoneNumberConfirmed);
        await AssertCreatedOnceAsync(true);
        await AssertNoConfirmationAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegistrationAssignsBasicAndOnlyLiveLocalDefaultsBeforeQueuingMail(bool external)
    {
        var expectedGroups = await SeedGroupsAsync();
        var order = new List<string>();
        _outbox.AddAsync(Arg.Any<IIntegrationEvent>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            order.Add("event");
            return Task.CompletedTask;
        });
        _jobs.Enqueue(Arg.Any<string>(), Arg.Any<Expression<Func<Task>>>()).Returns(_ =>
        {
            Assert.Null(Db.Database.CurrentTransaction);
            order.Add("job");
            return "deferred";
        });

        var id = await RegisterAsync(external, Service, Ct);

        var account = await Db.Users.AsNoTracking().SingleAsync(Ct);
        Assert.Equal(account.Id, id);
        Assert.Equal(Address, account.Email);
        Assert.Equal(Given, account.FirstName);
        Assert.Equal(Family, account.LastName);
        Assert.Equal(Login, account.UserName);
        Assert.True(account.IsActive);
        Assert.Equal(external, account.EmailConfirmed);
        Assert.False(account.PhoneNumberConfirmed);
        await AssertCreatedOnceAsync(external);
        await _manager.Received(1).AddToRoleAsync(Arg.Any<GhaylUser>(), Arg.Any<string>());
        await _manager.Received().AddToRoleAsync(Arg.Is<GhaylUser>(user => user.Id == id), "Basic");
        var memberships = await Db.UserGroups.AsNoTracking().ToListAsync(Ct);
        Assert.Equal(expectedGroups.Order(), memberships.Select(m => m.GroupId).Order());
        Assert.All(memberships, membership =>
        {
            Assert.Equal(id, membership.UserId);
            Assert.Equal(external ? "ExternalAuth" : "System", membership.AddedBy);
        });
        await using var other = _store.OpenOtherTenant();
        Assert.Empty(await other.UserGroups.AsNoTracking().ToListAsync(Ct));
        AssertRegistrationEvent(account, external);
        if (external)
        {
            Assert.Equal(["event"], order);
            await AssertNoConfirmationAsync();
        }
        else
        {
            Assert.Equal(["event", "job"], order);
            await _manager.Received(1).GenerateEmailConfirmationTokenAsync(Arg.Is<GhaylUser>(user => user.Id == id));
            var job = Assert.Single(_jobs.ReceivedCalls());
            Assert.Equal(nameof(IJobService.Enqueue), job.GetMethodInfo().Name);
            Assert.Equal("email", job.GetArguments()[0]);
            Assert.Empty(_mail.ReceivedCalls());
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ManagerFailureConcealsErrorsAndRollsBackStagedAccount(bool external, bool roleFailure)
    {
        var failure = IdentityResult.Failed(new IdentityError { Description = ManagerDetail });
        if (roleFailure)
        {
            _manager.AddToRoleAsync(Arg.Any<GhaylUser>(), Arg.Any<string>()).Returns(async call =>
            {
                Assert.Equal("Basic", call.Arg<string>());
                Assert.NotNull(Db.Database.CurrentTransaction);
                var staged = await Db.Users.AsNoTracking().SingleAsync(Ct).ConfigureAwait(false);
                Assert.Equal(call.Arg<GhaylUser>().Id, staged.Id);
                return failure;
            });
        }
        else if (external)
        {
            _manager.CreateAsync(Arg.Any<GhaylUser>()).Returns(failure);
        }
        else
        {
            _manager.CreateAsync(Arg.Any<GhaylUser>(), Arg.Any<string>()).Returns(failure);
        }

        var error = await RegistrationBoundaryChecks.ErrorAsync(
            () => RegisterAsync(external, Service, Ct), external ? ExternalFailure : LocalFailure);

        RegistrationBoundaryChecks.Excludes(error, ManagerDetail);
        await AssertCreatedOnceAsync(external);
        await _manager.Received(roleFailure ? 1 : 0).AddToRoleAsync(Arg.Any<GhaylUser>(), Arg.Any<string>());
        await AssertRolledBackAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OutboxFailureRollsBackAccountAndMembershipInSameTransaction(bool external)
    {
        var eligible = await SeedGroupsAsync();
        var failure = new InvalidOperationException("synthetic outbox failure");
        _outbox.AddAsync(Arg.Any<IIntegrationEvent>(), Arg.Any<CancellationToken>()).Returns(async call =>
        {
            Assert.NotNull(Db.Database.CurrentTransaction);
            var registration = Assert.IsType<UserRegisteredIntegrationEvent>(call.Arg<IIntegrationEvent>());
            // Flush all staged memberships in the transaction before simulating the failed outbox write.
            await Db.SaveChangesAsync(Ct).ConfigureAwait(false);
            Assert.Equal(registration.UserId, (await Db.Users.AsNoTracking().SingleAsync(Ct).ConfigureAwait(false)).Id);
            var staged = await Db.UserGroups.AsNoTracking().ToListAsync(Ct).ConfigureAwait(false);
            Assert.Equal(eligible.Order(), staged.Select(m => m.GroupId).Order());
            throw failure;
        });

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => RegisterAsync(external, Service, Ct));

        Assert.Same(failure, error);
        await AssertCreatedOnceAsync(external);
        Assert.Single(_outbox.ReceivedCalls());
        await AssertNoConfirmationAsync();
        await AssertNoPersistedRegistrationAsync();
    }

    [Fact]
    public async Task ConfirmationQueueFailureAfterCommitLeavesLocalAccountAndMembershipsIntact()
    {
        var eligible = await SeedGroupsAsync();
        var failure = new InvalidOperationException("synthetic queue failure");
        _jobs.Enqueue(Arg.Any<string>(), Arg.Any<Expression<Func<Task>>>()).Returns(_ =>
        {
            Assert.Null(Db.Database.CurrentTransaction);
            throw failure;
        });

        var error = await Record.ExceptionAsync(() => RegisterAsync(false, Service, Ct));

        // The persistence boundary is independent of how the service reports queue unavailability.
        if (error is not null)
        {
            Assert.Same(failure, error);
        }
        await AssertCreatedOnceAsync(false);
        Assert.Single(_jobs.ReceivedCalls());
        Assert.Empty(_mail.ReceivedCalls());
        Assert.Null(Db.Database.CurrentTransaction);
        var account = await Db.Users.AsNoTracking().SingleAsync(Ct);
        AssertRegistrationEvent(account, false);
        var memberships = await Db.UserGroups.AsNoTracking().ToListAsync(Ct);
        Assert.Equal(eligible.Order(), memberships.Select(m => m.GroupId).Order());
        Assert.All(memberships, membership => Assert.Equal(account.Id, membership.UserId));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RegistrationStopsBeforeChangesWhenCancelledOrSelectionDiffers(bool external, bool mismatch)
    {
        await using var other = _store.OpenOtherTenant();
        var service = CreateService(mismatch ? other : Db);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        Task Act() => RegisterAsync(external, service, caller.Token);

        if (mismatch)
        {
            await RegistrationBoundaryChecks.InvalidTenantAsync(Act);
        }
        else
        {
            await caller.CancelAsync();
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(Act);
            Assert.Equal(caller.Token, error.CancellationToken);
        }
        await AssertNoCreationAsync();
        Assert.Empty(await other.Users.AsNoTracking().ToListAsync(Ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationAfterCreateRollsBackBeforeAddingRole(bool external)
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        async Task<IdentityResult> StageAndCancelAsync(GhaylUser user)
        {
            Assert.NotNull(Db.Database.CurrentTransaction);
            var result = await WriteAsync(user).ConfigureAwait(false);
            Assert.Equal(user.Id, (await Db.Users.AsNoTracking().SingleAsync(Ct).ConfigureAwait(false)).Id);
            await caller.CancelAsync().ConfigureAwait(false);
            return result;
        }

        _manager.CreateAsync(Arg.Any<GhaylUser>()).Returns(call => StageAndCancelAsync(call.Arg<GhaylUser>()));
        _manager.CreateAsync(Arg.Any<GhaylUser>(), Arg.Any<string>())
            .Returns(call => StageAndCancelAsync(call.Arg<GhaylUser>()));

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => RegisterAsync(external, Service, caller.Token));

        Assert.Equal(caller.Token, error.CancellationToken);
        await AssertCreatedOnceAsync(external);
        await _manager.DidNotReceive().AddToRoleAsync(Arg.Any<GhaylUser>(), Arg.Any<string>());
        await AssertRolledBackAsync();
    }

    private UserRegistrationService CreateService(IdentityDbContext database) =>
        new(_manager, database, _jobs, _mail, _store.Selection, _outbox,
            _services.GetRequiredService<IStringLocalizer<IdentityResources>>());

    private static List<Claim> Profile() =>
    [
        new(ClaimTypes.Name, Login),
        new(ClaimTypes.Email, Address),
        new(ClaimTypes.GivenName, Given),
        new(ClaimTypes.Surname, Family),
        new("email_verified", "true")
    ];

    private static ClaimsPrincipal Principal(List<Claim> claims) => new(new ClaimsIdentity(claims, "synthetic"));

    private Task<string> RegisterAsync(bool external, UserRegistrationService service, CancellationToken ct) =>
        external ? service.GetOrCreateFromPrincipalAsync(Principal(Profile()), ct)
            : service.RegisterAsync(Given, Family, Address, Login, _password, _password, "+12025550128", Origin, ct);

    private async Task<IdentityResult> WriteAsync(GhaylUser account)
    {
        account.NormalizedEmail = account.Email?.ToUpperInvariant();
        account.NormalizedUserName = account.UserName?.ToUpperInvariant();
        Db.Users.Add(account);
        await Db.SaveChangesAsync(Ct).ConfigureAwait(false);
        return IdentityResult.Success;
    }

    private async Task<Guid[]> SeedGroupsAsync()
    {
        var first = Group.Create("First default", isDefault: true);
        var second = Group.Create("Second default", isDefault: true);
        var deleted = Group.Create("Retired", isDefault: true);
        deleted.Delete();
        Db.Groups.AddRange(first, second, deleted, Group.Create("Optional"));
        await Db.SaveChangesAsync(Ct).ConfigureAwait(false);
        var other = _store.OpenOtherTenant();
        await using var scope = other.ConfigureAwait(false);
        other.Groups.Add(Group.Create("Foreign default", isDefault: true));
        await other.SaveChangesAsync(Ct).ConfigureAwait(false);
        return [first.Id, second.Id];
    }

    private void AssertRegistrationEvent(GhaylUser account, bool external)
    {
        var write = Assert.Single(_outbox.ReceivedCalls());
        Assert.Equal(nameof(IOutboxStore.AddAsync), write.GetMethodInfo().Name);
        var registration = Assert.IsType<UserRegisteredIntegrationEvent>(write.GetArguments()[0]);
        Assert.NotEqual(Guid.Empty, registration.Id);
        Assert.NotEqual(default, registration.OccurredOnUtc);
        Assert.Equal(DateTimeKind.Utc, registration.OccurredOnUtc.Kind);
        Assert.False(string.IsNullOrWhiteSpace(registration.CorrelationId));
        Assert.Equal("acme", registration.TenantId);
        Assert.Equal(external ? "Identity.ExternalAuth" : "Identity", registration.Source);
        Assert.Equal(account.Id, registration.UserId);
        Assert.Equal(account.Email, registration.Email);
        Assert.Equal(account.FirstName, registration.FirstName);
        Assert.Equal(account.LastName, registration.LastName);
    }

    private async Task AssertCreatedOnceAsync(bool external)
    {
        await _manager.Received(external ? 1 : 0).CreateAsync(Arg.Any<GhaylUser>()).ConfigureAwait(false);
        await _manager.Received(external ? 0 : 1).CreateAsync(Arg.Any<GhaylUser>(), Arg.Any<string>()).ConfigureAwait(false);
        if (!external)
        {
            await _manager.Received().CreateAsync(Arg.Any<GhaylUser>(), _password).ConfigureAwait(false);
        }
    }

    private async Task AssertNoCreationAsync(bool existingAccount = false)
    {
        await _manager.DidNotReceive().CreateAsync(Arg.Any<GhaylUser>()).ConfigureAwait(false);
        await _manager.DidNotReceive().CreateAsync(Arg.Any<GhaylUser>(), Arg.Any<string>()).ConfigureAwait(false);
        await _manager.DidNotReceive().AddToRoleAsync(Arg.Any<GhaylUser>(), Arg.Any<string>()).ConfigureAwait(false);
        Assert.Empty(_outbox.ReceivedCalls());
        await AssertNoConfirmationAsync().ConfigureAwait(false);
        if (!existingAccount)
        {
            Assert.Empty(await Db.Users.AsNoTracking().ToListAsync(Ct).ConfigureAwait(false));
        }
        Assert.Empty(await Db.UserGroups.AsNoTracking().ToListAsync(Ct).ConfigureAwait(false));
    }

    private async Task AssertRolledBackAsync()
    {
        Assert.Empty(_outbox.ReceivedCalls());
        await AssertNoConfirmationAsync().ConfigureAwait(false);
        await AssertNoPersistedRegistrationAsync().ConfigureAwait(false);
    }

    private async Task AssertNoPersistedRegistrationAsync()
    {
        Assert.Null(Db.Database.CurrentTransaction);
        Assert.Empty(await Db.Users.AsNoTracking().ToListAsync(Ct).ConfigureAwait(false));
        Assert.Empty(await Db.UserGroups.AsNoTracking().ToListAsync(Ct).ConfigureAwait(false));
    }

    private async Task AssertNoConfirmationAsync()
    {
        await _manager.DidNotReceive().GenerateEmailConfirmationTokenAsync(Arg.Any<GhaylUser>()).ConfigureAwait(false);
        Assert.Empty(_jobs.ReceivedCalls());
        Assert.Empty(_mail.ReceivedCalls());
    }
}
