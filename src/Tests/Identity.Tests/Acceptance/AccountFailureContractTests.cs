using System.Linq.Expressions;
using System.Net;
using System.Text.Encodings.Web;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Identity.Authorization.Jwt;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Identity.Tests.Acceptance;

public sealed class AccountFailureContractTests
{
    private const string Address = "Member+Billing@example.invalid";
    private const string Tenant = "acme";
    private const string Origin = "https://accounts.example.invalid:8443";
    private const string Proof = "تأكيد+?&/%=💡_!";
    private const string EncodedProof = "2KrYo9mD2YrYrys_Ji8lPfCfkqFfIQ";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static AuthenticationScheme Bearer => new(JwtBearerDefaults.AuthenticationScheme, null, typeof(JwtBearerHandler));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ForbiddenThrowsBeforeReturningATaskEvenIfTheCallerDisconnected(bool canceled)
    {
        var options = ConfigureBearer();
        var http = new DefaultHttpContext { RequestAborted = new CancellationToken(canceled) };
        var context = new ForbiddenContext(http, Bearer, options);
        void Invoke() => _ = options.Events.Forbidden(context);

        var error = Assert.Throws<ForbiddenException>(Invoke);

        Descriptor(error, HttpStatusCode.Forbidden, "Unauthorized access.", "Error.ForbiddenAccess", null);
        Assert.False(http.Response.HasStarted);
        Assert.Equal(StatusCodes.Status200OK, http.Response.StatusCode);
        Assert.False(http.Items.ContainsKey("JwtAuthFailure"));
    }

    [Fact]
    public async Task ADisconnectedRequestCancelsFailureImmediatelyAndValidationThroughItsReturnedTask()
    {
        var canceled = new CancellationToken(canceled: true);
        var http = new DefaultHttpContext { RequestAborted = canceled };
        var options = ConfigureBearer();
        var failure = new AuthenticationFailedContext(http, Bearer, options)
        {
            Exception = new InvalidOperationException("Synthetic diagnostic")
        };
        void Reject() => _ = options.Events.AuthenticationFailed(failure);

        var immediate = Assert.Throws<OperationCanceledException>(Reject);
        Assert.Equal(canceled, immediate.CancellationToken);
        Assert.Null(failure.Result);
        var validation = new TokenValidatedContext(http, Bearer, options);
        var returned = options.Events.TokenValidated(validation);
        var deferred = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => returned);
        Assert.True(returned.IsCanceled);
        Assert.Equal(canceled, deferred.CancellationToken);
        Assert.Null(validation.Result);
        Assert.False(http.Items.ContainsKey("JwtAuthFailure"));
    }

    [Fact]
    public async Task AuthenticationFailureReturnsACompletedRejectionWithoutTheProviderMessage()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var options = ConfigureBearer();
        var http = new DefaultHttpContext { RequestServices = services, RequestAborted = Ct };
        var failure = new AuthenticationFailedContext(http, Bearer, options)
        {
            Exception = new InvalidOperationException("Synthetic diagnostic")
        };

        var returned = options.Events.AuthenticationFailed(failure);

        Assert.True(returned.IsCompletedSuccessfully);
        await returned;
        Assert.Equal("Rejected bearer token", failure.Result?.Failure?.Message);
        Assert.Equal("Rejected bearer token", http.Items["JwtAuthFailure"]);
        Assert.False(http.Response.HasStarted);
    }

    [Theory]
    [InlineData(nameof(AccountScope.AdminsCannotBeDeactivated))]
    [InlineData(nameof(AccountScope.CannotDeactivateSelf))]
    [InlineData(nameof(AccountScope.EmailAlreadyConfirmed))]
    [InlineData(nameof(AccountScope.EmailClaimRequired))]
    [InlineData(nameof(AccountScope.EmailConfirmationError))]
    [InlineData(nameof(AccountScope.EmailConfirmationFailedWithErrors))]
    [InlineData(nameof(AccountScope.ErrorResettingPassword))]
    [InlineData(nameof(AccountScope.FailedToChangePassword))]
    [InlineData(nameof(AccountScope.FailedToCreateUserFromPrincipal))]
    [InlineData(nameof(AccountScope.PasswordsDoNotMatch))]
    [InlineData(nameof(AccountScope.PhoneConfirmationError))]
    [InlineData(nameof(AccountScope.PhoneConfirmationFailedFor))]
    [InlineData(nameof(AccountScope.ProfileImageUrlNotAllowed))]
    [InlineData(nameof(AccountScope.TenantMustHaveActiveAdmin))]
    [InlineData(nameof(AccountScope.ToggleStatusFailed))]
    [InlineData(nameof(AccountScope.UnableToRegisterUser))]
    [InlineData(nameof(AccountScope.UpdateProfileFailed))]
    [InlineData(nameof(AccountScope.UpdateProfileImageFailed))]
    public void AccountFailuresKeepRawMessageAndOrderedLocalizationArguments(string factory)
    {
        const string details = "First detail, ثم الثاني";
        const string phone = "+12025550174";
        var failure = factory switch
        {
            nameof(AccountScope.AdminsCannotBeDeactivated) => AccountScope.AdminsCannotBeDeactivated(),
            nameof(AccountScope.CannotDeactivateSelf) => AccountScope.CannotDeactivateSelf(),
            nameof(AccountScope.EmailAlreadyConfirmed) => AccountScope.EmailAlreadyConfirmed(Address),
            nameof(AccountScope.EmailClaimRequired) => AccountScope.EmailClaimRequired(),
            nameof(AccountScope.EmailConfirmationError) => AccountScope.EmailConfirmationError(),
            nameof(AccountScope.EmailConfirmationFailedWithErrors) => AccountScope.EmailConfirmationFailedWithErrors(Address, details),
            nameof(AccountScope.ErrorResettingPassword) => AccountScope.ErrorResettingPassword(),
            nameof(AccountScope.FailedToChangePassword) => AccountScope.FailedToChangePassword(),
            nameof(AccountScope.FailedToCreateUserFromPrincipal) => AccountScope.FailedToCreateUserFromPrincipal(),
            nameof(AccountScope.PasswordsDoNotMatch) => AccountScope.PasswordsDoNotMatch(),
            nameof(AccountScope.PhoneConfirmationError) => AccountScope.PhoneConfirmationError(),
            nameof(AccountScope.PhoneConfirmationFailedFor) => AccountScope.PhoneConfirmationFailedFor(phone),
            nameof(AccountScope.ProfileImageUrlNotAllowed) => AccountScope.ProfileImageUrlNotAllowed(),
            nameof(AccountScope.TenantMustHaveActiveAdmin) => AccountScope.TenantMustHaveActiveAdmin(),
            nameof(AccountScope.ToggleStatusFailed) => AccountScope.ToggleStatusFailed(),
            nameof(AccountScope.UnableToRegisterUser) => AccountScope.UnableToRegisterUser(),
            nameof(AccountScope.UpdateProfileFailed) => AccountScope.UpdateProfileFailed(),
            nameof(AccountScope.UpdateProfileImageFailed) => AccountScope.UpdateProfileImageFailed(),
            _ => throw new ArgumentOutOfRangeException(nameof(factory))
        };
        object[] arguments = factory switch
        {
            nameof(AccountScope.EmailAlreadyConfirmed) => [Address],
            nameof(AccountScope.EmailConfirmationFailedWithErrors) => [Address, details],
            nameof(AccountScope.PhoneConfirmationFailedFor) => [phone],
            _ => []
        };

        BadRequest(failure, "Identity." + factory, arguments);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void MissingTenantPreservesTheAuthenticationFallback(string? tenant)
    {
        var error = Assert.Throws<UnauthorizedException>(() => AccountScope.RequireTenant(tenant));
        Descriptor(error, HttpStatusCode.Unauthorized, "Authentication failed.", "Error.InvalidTenant", typeof(SharedResources));
    }

    [Fact]
    public async Task RecoveryChecksStoreSelectionAndOriginEvenBeforeAnEmptyAddress()
    {
        await using var store = new ScopedAccountStore(Tenant);
        await store.InitializeAsync();
        await using var other = store.OpenOtherTenant();
        using var manager = RegistrationBoundaryChecks.NewManager();
        var error = Assert.Throws<UnauthorizedException>(() => AccountWrites.Tenant(store.Selection, other));
        Descriptor(error, HttpStatusCode.Unauthorized, "Authentication failed.", "Error.InvalidTenant", typeof(SharedResources));

        var service = Passwords(store, manager);
        var invalid = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.ForgotPasswordAsync(" ", Origin + "/unexpected", Ct));
        Assert.Equal("value", invalid.ParamName);
        Assert.StartsWith("Expected a resolved frontend origin.", invalid.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("anonymous", "Error.NoCurrentUser")]
    [InlineData("empty", "Error.NoCurrentUser")]
    [InlineData("missing", "Error.NoCurrentUser")]
    [InlineData("foreign", "Error.InvalidTenant")]
    public async Task StatusRequiresAnAuthenticatedActorInTheSelectedTenant(string condition, string key)
    {
        await using var store = new ScopedAccountStore(Tenant);
        await store.InitializeAsync();
        using var manager = RegistrationBoundaryChecks.NewManager();
        await store.BindAsync(manager);
        var current = Substitute.For<ICurrentUser>();
        current.GetUserId().Returns(condition == "empty" ? Guid.Empty : Guid.NewGuid());
        current.IsAuthenticated().Returns(condition != "anonymous");
        current.GetTenant().Returns(condition == "foreign" ? "ACME" : Tenant);
        var audit = Substitute.For<IAuditClient>();
        var service = new UserStatusService(manager, store.Selection, current, audit);

        var error = await Assert.ThrowsAsync<UnauthorizedException>(() => service.DeleteAsync("target", Ct));

        Descriptor(error, HttpStatusCode.Unauthorized, "Authentication failed.", key, typeof(SharedResources));
        Assert.Empty(audit.ReceivedCalls());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task StatusDenialUsesTheIdentityDescriptorBeforeAnAbsentTargetCanBeReported(bool active, bool admin)
    {
        await using var store = new ScopedAccountStore(Tenant);
        await store.InitializeAsync();
        using var manager = RegistrationBoundaryChecks.NewManager();
        var actor = new GhaylUser { UserName = "operator", IsActive = active };
        await store.BindAsync(manager, actor);
        manager.IsInRoleAsync(actor, RoleConstants.Admin).Returns(admin);
        var audit = Substitute.For<IAuditClient>();
        var status = new UserStatusService(manager, store.Selection, Current(actor), audit);

        var error = await Assert.ThrowsAsync<ForbiddenException>(() => status.ToggleStatusAsync(true, "absent", Ct));

        Descriptor(error, HttpStatusCode.Forbidden, "Unauthorized access.",
            "Identity.OnlyAdminsCanChangeStatus", typeof(IdentityResources));
        var decision = Assert.Single(audit.ReceivedCalls());
        Assert.Equal(nameof(IAuditClient.WriteSecurityAsync), decision.GetMethodInfo().Name);
        Assert.Equal("ActorNotAdmin", decision.GetArguments()[4]);
    }

    [Fact]
    public async Task AnUnsuccessfulStatusWriteRestoresTheAccountAndKeepsTheFailureGeneric()
    {
        await using var store = new ScopedAccountStore(Tenant);
        await store.InitializeAsync();
        using var manager = RegistrationBoundaryChecks.NewManager();
        var actor = new GhaylUser { UserName = "operator", IsActive = true };
        var target = new GhaylUser
        {
            UserName = "member", IsActive = true, SecurityStamp = Guid.NewGuid().ToString("N"),
            RefreshToken = Guid.NewGuid().ToString("N"), RefreshTokenExpiryTime = DateTime.UnixEpoch.AddYears(90)
        };
        await store.BindAsync(manager, actor);
        store.Database.Users.Add(target);
        await store.Database.SaveChangesAsync(Ct);
        var original = (target.SecurityStamp, target.RefreshToken, target.RefreshTokenExpiryTime);
        manager.IsInRoleAsync(actor, RoleConstants.Admin).Returns(true);
        manager.IsInRoleAsync(target, RoleConstants.Admin).Returns(false);
        IList<GhaylUser> admins = [actor];
        manager.GetUsersInRoleAsync(RoleConstants.Admin).Returns(admins);
        manager.SupportsUserSecurityStamp.Returns(true);
        manager.UpdateSecurityStampAsync(target).Returns(_ =>
        {
            target.SecurityStamp = Guid.NewGuid().ToString("N");
            return IdentityResult.Failed(new IdentityError { Description = "Internal store detail" });
        });
        var audit = Substitute.For<IAuditClient>();
        var status = new UserStatusService(manager, store.Selection, Current(actor), audit);

        var error = await Assert.ThrowsAsync<CustomException>(() => status.DeleteAsync(target.Id, Ct));

        BadRequest(error, "Identity.ToggleStatusFailed");
        await manager.Received(1).UpdateSecurityStampAsync(target);
        Assert.True(target.IsActive);
        Assert.Equal(original, (target.SecurityStamp, target.RefreshToken, target.RefreshTokenExpiryTime));
        Assert.Empty(target.DomainEvents);
        Assert.Empty(audit.ReceivedCalls());
    }

    [Theory]
    [InlineData("status")]
    [InlineData("reset")]
    [InlineData("change")]
    public async Task MissingAccountsKeepTheResourceFallbackAndTheUserNotFoundDescriptor(string operation)
    {
        await using var store = new ScopedAccountStore(Tenant);
        await store.InitializeAsync();
        using var manager = RegistrationBoundaryChecks.NewManager();
        var actor = new GhaylUser { UserName = "operator", IsActive = true };
        await store.BindAsync(manager, actor);
        manager.IsInRoleAsync(actor, RoleConstants.Admin).Returns(true);
        var status = new UserStatusService(manager, store.Selection, Current(actor), Substitute.For<IAuditClient>());
        var passwords = Passwords(store, manager);
        var proposed = Guid.NewGuid().ToString("N");
        Task Invoke() => operation switch
        {
            "status" => status.DeleteAsync("absent", Ct),
            "reset" => passwords.ResetPasswordAsync(Address, proposed, string.Empty, Ct),
            "change" => passwords.ChangePasswordAsync(Proof, proposed, proposed, "absent", Ct),
            _ => throw new InvalidOperationException("Unexpected account operation.")
        };

        var error = await Assert.ThrowsAsync<NotFoundException>(Invoke);

        Descriptor(error, HttpStatusCode.NotFound, "Resource not found.", "Identity.UserNotFound", typeof(IdentityResources));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task PasswordFailureDoesNotExposeStoreDetailsOrAdvanceAccountState(bool reset, bool reused)
    {
        await using var store = new ScopedAccountStore(Tenant);
        await store.InitializeAsync();
        using var manager = RegistrationBoundaryChecks.NewManager();
        var marker = Guid.NewGuid().ToString("N");
        var user = new GhaylUser { UserName = "member", Email = Address, RefreshToken = marker };
        await store.BindAsync(manager, user);
        var history = Substitute.For<IPasswordHistoryService>();
        var expiry = Substitute.For<IPasswordExpiryService>();
        var proposed = Guid.NewGuid().ToString("N");
        history.IsPasswordInHistoryAsync(user.Id, proposed, Ct).Returns(reused);
        var rejection = IdentityResult.Failed(new IdentityError { Description = "Internal store detail" });
        manager.ChangePasswordAsync(user, Proof, proposed).Returns(rejection);
        manager.ResetPasswordAsync(user, Proof, proposed).Returns(rejection);
        var passwords = new UserPasswordService(manager, store.Database, Substitute.For<IJobService>(),
            Substitute.For<IMailService>(), store.Selection, history, expiry);

        var error = await Assert.ThrowsAsync<CustomException>(() => reset
            ? passwords.ResetPasswordAsync(Address, proposed, EncodedProof, Ct)
            : passwords.ChangePasswordAsync(Proof, proposed, proposed, user.Id, Ct));

        BadRequest(error, reset ? "Identity.ErrorResettingPassword" : "Identity.FailedToChangePassword");
        await history.Received(1).IsPasswordInHistoryAsync(user.Id, proposed, Ct);
        await manager.Received(reset && !reused ? 1 : 0).ResetPasswordAsync(user, Proof, proposed);
        await manager.Received(!reset && !reused ? 1 : 0).ChangePasswordAsync(user, Proof, proposed);
        await history.DidNotReceive().SavePasswordHistoryAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Empty(expiry.ReceivedCalls());
        Assert.Equal(marker, user.RefreshToken);
        Assert.Empty(user.DomainEvents);
    }

    [Fact]
    public async Task RecoveryPreservesTheStoredAddressAndEncodesTheSameDeferredLinkForBothMailFormats()
    {
        const string selected = "acme+unit&region";
        await using var store = new ScopedAccountStore(selected);
        await store.InitializeAsync();
        using var manager = RegistrationBoundaryChecks.NewManager();
        var user = new GhaylUser { UserName = "member", Email = Address };
        await store.BindAsync(manager, user);
        manager.GeneratePasswordResetTokenAsync(user).Returns(Proof);
        var jobs = Substitute.For<IJobService>();
        var mail = Substitute.For<IMailService>();
        mail.SendAsync(Arg.Any<MailRequest>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        var passwords = Passwords(store, manager, jobs, mail);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        await passwords.ForgotPasswordAsync("member+billing@example.invalid", Origin + "/", request.Token);
        await request.CancelAsync();

        Assert.Empty(mail.ReceivedCalls());
        var job = Assert.Single(jobs.ReceivedCalls());
        Assert.Equal(nameof(IJobService.Enqueue), job.GetMethodInfo().Name);
        var delivery = Assert.IsAssignableFrom<Expression<Func<Task>>>(Assert.Single(job.GetArguments()));
        await delivery.Compile()();
        var sent = Assert.Single(mail.ReceivedCalls());
        Assert.Equal(nameof(IMailService.SendAsync), sent.GetMethodInfo().Name);
        Assert.Equal(CancellationToken.None, sent.GetArguments()[1]);
        var message = Assert.IsType<MailRequest>(sent.GetArguments()[0]);
        Assert.Equal(Address, Assert.Single(message.To));
        Assert.Empty(message.Cc);
        Assert.Empty(message.Bcc);
        Assert.Equal("Reset Password", message.Subject);
        string url = $"{Origin}/reset-password?token={EncodedProof}&email={UrlEncoder.Default.Encode(Address)}&tenant=acme%2Bunit%26region";
        Assert.Equal($"Reset Password\n{url}", message.TextBody);
        Assert.Equal($"<p><a href=\"{HtmlEncoder.Default.Encode(url)}\">Reset Password</a></p>", message.Body);
    }

    private static void BadRequest(CustomException failure, string key, params object[] arguments)
    {
        Assert.IsType<CustomException>(failure);
        Descriptor(failure, HttpStatusCode.BadRequest, key, key, typeof(IdentityResources), arguments);
    }

    private static void Descriptor(CustomException failure, HttpStatusCode status, string fallback,
        string key, Type? source, params object[] arguments)
    {
        Assert.Equal(status, failure.StatusCode);
        Assert.Equal(fallback, failure.Message);
        Assert.Equal(key, failure.MessageKey);
        Assert.Equal(source, failure.ResourceSource);
        Assert.Equal(arguments, failure.MessageArgs);
        Assert.Empty(failure.ErrorMessages);
        Assert.Null(failure.InnerException);
    }

    private static JwtBearerOptions ConfigureBearer()
    {
        var options = new JwtBearerOptions();
        var policy = new JwtOptions { SigningKey = Guid.NewGuid().ToString("N") };
        new ConfigureJwtBearerOptions(Options.Create(policy), new ConfigurationBuilder().Build(),
            Substitute.For<IHostEnvironment>()).Configure(Bearer.Name, options);
        return options;
    }

    private static ICurrentUser Current(GhaylUser actor)
    {
        var current = Substitute.For<ICurrentUser>();
        current.IsAuthenticated().Returns(true);
        current.GetUserId().Returns(Guid.Parse(actor.Id));
        current.GetTenant().Returns(Tenant);
        return current;
    }

    private static UserPasswordService Passwords(ScopedAccountStore store, UserManager<GhaylUser> manager,
        IJobService? jobs = null, IMailService? mail = null) =>
        new(manager, store.Database, jobs ?? Substitute.For<IJobService>(), mail ?? Substitute.For<IMailService>(),
            store.Selection, Substitute.For<IPasswordHistoryService>(), Substitute.For<IPasswordExpiryService>());
}
