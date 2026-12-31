using System.Text;
using System.Text.Json;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Domain.Events;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Identity.Tests.Acceptance;

public sealed class AccountAccessContractTests
{
    private const string Tenant = "acme";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static AuthenticationScheme Bearer => new(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler));

    [Fact]
    public void TenantGraceUsesBillingAndAllowsAnExplicitZero()
    {
        const string section = TenantGraceOptions.SectionName;
        Assert.Equal("Billing", section);
        Assert.Equal(7, new TenantGraceOptions().GracePeriodDays);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Billing:GracePeriodDays"] = "0" }).Build();
        var bound = configuration.GetSection(section).Get<TenantGraceOptions>();
        Assert.NotNull(bound);
        Assert.Equal(0, bound.GracePeriodDays);
    }

    [Fact]
    public void OnlyTheExactBearerSchemeGetsTheValidationPolicy()
    {
        var policy = BearerPolicy(Environments.Production);
        var options = new JwtBearerOptions { SaveToken = true, RequireHttpsMetadata = false };
        var original = options.Events;
        policy.Configure(options);
        policy.Configure("bearer", options);
        Assert.Same(original, options.Events);
        Assert.True(options.SaveToken);
        Assert.False(options.RequireHttpsMetadata);

        policy.Configure(Bearer.Name, options);
        Assert.True(options.RequireHttpsMetadata);
        Assert.False(options.IncludeErrorDetails);
        Assert.False(options.SaveToken);
        var validation = options.TokenValidationParameters;
        Assert.True(validation.RequireSignedTokens);
        Assert.True(validation.ValidateIssuerSigningKey);
        Assert.True(validation.ValidateIssuer);
        Assert.True(validation.RequireAudience);
        Assert.True(validation.ValidateAudience);
        Assert.True(validation.RequireExpirationTime);
        Assert.True(validation.ValidateLifetime);
        Assert.Equal("HS256", Assert.Single(validation.ValidAlgorithms!));
        Assert.Equal(TimeSpan.FromMinutes(2), validation.ClockSkew);
    }

    [Theory]
    [InlineData("Development", "Authorization scheme mismatch")]
    [InlineData("Production", null)]
    public async Task ChallengeLocalizesTheProblemAndLimitsDiagnosticsToDevelopment(string environment, string? reason)
    {
        await using var services = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        var localizer = services.GetRequiredService<IStringLocalizer<SharedResources>>();
        var options = new JwtBearerOptions();
        BearerPolicy(environment).Configure(Bearer.Name, options);
        await using var output = new MemoryStream();
        var http = new DefaultHttpContext { RequestServices = services, RequestAborted = Ct, TraceIdentifier = "test-trace" };
        http.Response.Body = output;
        http.Request.Path = "/account";
        http.Request.QueryString = new QueryString("?detail=private-query");
        http.Request.Headers.Authorization = "Other private-header";
        var challenge = new JwtBearerChallengeContext(http, Bearer, options, new AuthenticationProperties());

        await options.Events.Challenge(challenge);

        Assert.True(challenge.Handled);
        Assert.Equal(StatusCodes.Status401Unauthorized, http.Response.StatusCode);
        Assert.Equal("application/problem+json", http.Response.ContentType?.Split(';')[0]);
        using var document = JsonDocument.Parse(output.ToArray());
        var problem = document.RootElement;
        Assert.Equal(401, problem.GetProperty("status").GetInt32());
        Assert.Equal("https://datatracker.ietf.org/doc/html/rfc7235#section-3.1", problem.GetProperty("type").GetString());
        Assert.Equal(localizer["Error.Unauthorized"].Value, problem.GetProperty("title").GetString());
        Assert.Equal(localizer["Error.AuthenticationRequired"].Value, problem.GetProperty("detail").GetString());
        Assert.Equal("/account", problem.GetProperty("instance").GetString());
        Assert.Equal(http.TraceIdentifier, problem.GetProperty("traceId").GetString());
        Assert.Equal(reason is not null, problem.TryGetProperty("reason", out var diagnostic));
        if (reason is not null)
        {
            Assert.Equal(reason, diagnostic.GetString());
        }

        Assert.DoesNotContain("private-", problem.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/NOTIFICATIONS/connect", true)]
    [InlineData("/api/v1/realtime/hub", true)]
    [InlineData("/notifications-list", false)]
    [InlineData("/api/v1/realtime/hubs", false)]
    public async Task QueryCredentialsAreLimitedToHubSegmentsAndMustBeUnambiguous(string path, bool hub)
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services, RequestAborted = Ct };
        var options = new JwtBearerOptions();
        BearerPolicy(Environments.Production).Configure(Bearer.Name, options);
        http.Request.Path = path;
        http.Request.QueryString = new QueryString("?access_token=first");
        var single = new MessageReceivedContext(http, Bearer, options);
        await options.Events.MessageReceived(single);
        Assert.Equal(hub ? "first" : null, single.Token);

        http.Request.QueryString = new QueryString("?access_token=first&access_token=second");
        var repeated = new MessageReceivedContext(http, Bearer, options);
        await options.Events.MessageReceived(repeated);
        Assert.Null(repeated.Token);
        Assert.Equal(hub ? "Rejected bearer token" : null, repeated.Result?.Failure?.Message);
    }

    [Fact]
    public async Task RecoverySkipsAnAccountWhoseStoredAddressHasBeenCleared()
    {
        await using var store = new ScopedAccountStore(Tenant);
        await store.InitializeAsync();
        using var manager = RegistrationBoundaryChecks.NewManager();
        var user = Account("member");
        string lookup = user.Email!;
        await store.BindAsync(manager, user);
        user.Email = " ";
        await store.Database.SaveChangesAsync(Ct);
        var jobs = Substitute.For<IJobService>();
        var mail = Substitute.For<IMailService>();
        var recovery = new UserPasswordService(manager, store.Database, jobs, mail, store.Selection,
            Substitute.For<IPasswordHistoryService>(), Substitute.For<IPasswordExpiryService>());

        await recovery.ForgotPasswordAsync(lookup, "https://accounts.example.invalid", Ct);

        await manager.DidNotReceive().GeneratePasswordResetTokenAsync(Arg.Any<GhaylUser>());
        Assert.Empty(jobs.ReceivedCalls());
        Assert.Empty(mail.ReceivedCalls());
    }

    [Fact]
    public async Task CancellationDuringTokenGenerationPreventsDeferredDelivery()
    {
        await using var store = new ScopedAccountStore(Tenant);
        await store.InitializeAsync();
        using var manager = RegistrationBoundaryChecks.NewManager();
        var member = Account("member");
        await store.BindAsync(manager, member);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        manager.GeneratePasswordResetTokenAsync(member).Returns(async _ =>
        {
            await stop.CancelAsync();
            return Guid.NewGuid().ToString("N");
        });
        var jobs = Substitute.For<IJobService>();
        var mail = Substitute.For<IMailService>();
        var service = new UserPasswordService(manager, store.Database, jobs, mail, store.Selection,
            Substitute.For<IPasswordHistoryService>(), Substitute.For<IPasswordExpiryService>());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.ForgotPasswordAsync(member.Email!, "https://accounts.example.invalid", stop.Token));

        await manager.Received(1).GeneratePasswordResetTokenAsync(member);
        Assert.Empty(jobs.ReceivedCalls());
        Assert.Empty(mail.ReceivedCalls());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SuccessfulPasswordReplacementClearsRefreshStateAndRecordsTheRightEvent(bool reset)
    {
        await using var store = new ScopedAccountStore(Tenant);
        await store.InitializeAsync();
        using var manager = RegistrationBoundaryChecks.NewManager();
        var user = Account("member");
        await store.BindAsync(manager, user);
        var history = Substitute.For<IPasswordHistoryService>();
        var expiry = Substitute.For<IPasswordExpiryService>();
        var service = new UserPasswordService(manager, store.Database, Substitute.For<IJobService>(),
            Substitute.For<IMailService>(), store.Selection, history, expiry);
        var proof = Guid.NewGuid().ToString("N");
        var replacement = Guid.NewGuid().ToString("N");
        history.IsPasswordInHistoryAsync(user.Id, replacement, Ct).Returns(false);
        if (reset)
        {
            manager.ResetPasswordAsync(user, proof, replacement).Returns(IdentityResult.Success);
            await service.ResetPasswordAsync(user.Email!, replacement, WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(proof)), Ct);
        }
        else
        {
            manager.ChangePasswordAsync(user, proof, replacement).Returns(IdentityResult.Success);
            await service.ChangePasswordAsync(proof, replacement, replacement, user.Id, Ct);
        }

        await history.Received(1).IsPasswordInHistoryAsync(user.Id, replacement, Ct);
        await expiry.Received(1).UpdateLastPasswordChangeDateAsync(user.Id, Ct);
        await history.Received(1).SavePasswordHistoryAsync(user.Id, Ct);
        var persisted = await store.Database.Users.AsNoTracking().SingleAsync(Ct);
        Assert.Null(persisted.RefreshToken);
        Assert.Equal(DateTime.UnixEpoch, persisted.RefreshTokenExpiryTime);
        var changed = Assert.IsType<PasswordChangedEvent>(Assert.Single(user.DomainEvents));
        Assert.Equal((user.Id, Tenant, reset), (changed.UserId, changed.TenantId, changed.WasReset));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SoftDeleteRechecksTheAdminRosterAndAuditsOnlyTheDecision(bool stillAdmin)
    {
        await using var store = new ScopedAccountStore(Tenant);
        await store.InitializeAsync();
        using var manager = RegistrationBoundaryChecks.NewManager();
        var actor = Account("operator");
        var target = Account("member");
        await store.BindAsync(manager, actor);
        store.Database.Users.Add(target);
        await store.Database.SaveChangesAsync(Ct);
        var current = Substitute.For<ICurrentUser>();
        current.GetTenant().Returns(Tenant);
        current.IsAuthenticated().Returns(true);
        current.GetUserId().Returns(Guid.Parse(actor.Id));
        manager.IsInRoleAsync(actor, RoleConstants.Admin).Returns(true);
        manager.IsInRoleAsync(target, RoleConstants.Admin).Returns(false);
        IList<GhaylUser> admins = stillAdmin ? [actor] : [];
        manager.GetUsersInRoleAsync(RoleConstants.Admin).Returns(admins);
        manager.SupportsUserSecurityStamp.Returns(true);
        manager.UpdateSecurityStampAsync(target).Returns(IdentityResult.Success);
        var audit = Substitute.For<IAuditClient>();
        var service = new UserStatusService(manager, store.Selection, current, audit);

        if (stillAdmin)
        {
            await service.DeleteAsync(target.Id, Ct);
            Assert.False(target.IsActive);
            Assert.Null(target.RefreshToken);
            Assert.Equal(DateTime.UnixEpoch, target.RefreshTokenExpiryTime);
            await manager.Received(1).UpdateSecurityStampAsync(target);
            var activity = Assert.Single(audit.ReceivedCalls());
            Assert.Equal(nameof(IAuditClient.WriteActivityAsync), activity.GetMethodInfo().Name);
            var args = activity.GetArguments();
            Assert.Equal(ActivityKind.Command, args[0]);
            Assert.Equal("ToggleUserStatus", args[1]);
            Assert.Equal(204, args[2]);
            Assert.Equal(BodyCapture.None, args[4]);
            AssertMetadata(args[7]);
            var outcome = JsonSerializer.SerializeToElement(args[8]);
            Assert.Equal("outcome", Assert.Single(outcome.EnumerateObject()).Name);
            Assert.Equal("success", outcome.GetProperty("outcome").GetString());
            Assert.Equal(AuditSeverity.Information, args[9]);
            Assert.Equal("Identity", args[10]);
            Assert.Equal(Ct, args[11]);
        }
        else
        {
            await RegistrationBoundaryChecks.ErrorAsync(() => service.DeleteAsync(target.Id, Ct),
                "Identity.TenantMustHaveActiveAdmin");
            Assert.True(target.IsActive);
            Assert.NotNull(target.RefreshToken);
            await manager.DidNotReceive().UpdateSecurityStampAsync(Arg.Any<GhaylUser>());
            var denial = Assert.Single(audit.ReceivedCalls());
            Assert.Equal(nameof(IAuditClient.WriteSecurityAsync), denial.GetMethodInfo().Name);
            var args = denial.GetArguments();
            Assert.Equal(SecurityAction.PolicyFailed, args[0]);
            Assert.Equal(actor.Id, args[1]);
            Assert.Equal("NoActiveAdmins", args[4]);
            AssertMetadata(args[5]);
            Assert.Equal(AuditSeverity.Warning, args[6]);
            Assert.Equal("Identity", args[7]);
            Assert.Equal(Ct, args[8]);
        }

        void AssertMetadata(object? value)
        {
            var fields = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(value);
            Assert.Equal(["action", "actorId", "targetUserId", "tenant"], fields.Keys.Order(StringComparer.Ordinal));
            Assert.Equal(actor.Id, fields["actorId"]);
            Assert.Equal(target.Id, fields["targetUserId"]);
            Assert.Equal(Tenant, fields["tenant"]);
            Assert.Equal("deactivate", fields["action"]);
        }
    }

    private static GhaylUser Account(string name) => new()
    {
        UserName = name,
        Email = name + "@example.invalid",
        IsActive = true,
        RefreshToken = Guid.NewGuid().ToString("N"),
        RefreshTokenExpiryTime = DateTime.UnixEpoch.AddYears(90)
    };

    private static ConfigureJwtBearerOptions BearerPolicy(string environment)
    {
        var host = Substitute.For<IHostEnvironment>();
        host.EnvironmentName.Returns(environment);
        var settings = new JwtOptions { SigningKey = Guid.NewGuid().ToString("N"), Issuer = "issuer", Audience = "audience" };
        return new ConfigureJwtBearerOptions(Options.Create(settings), new ConfigurationBuilder().Build(), host);
    }
}
