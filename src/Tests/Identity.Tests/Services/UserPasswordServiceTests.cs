using System.Linq.Expressions;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Identity;
using NSubstitute;

namespace Identity.Tests.Services;

/// <summary>
/// Tests for UserPasswordService.ForgotPasswordAsync — focuses on the reset-link format
/// (regression cover for the double-slash, missing-tenant and unencoded-email defects).
/// </summary>
public sealed class UserPasswordServiceTests : IAsyncLifetime
{
    private readonly ScopedAccountStore _accounts = new("acme");
    public ValueTask InitializeAsync() => _accounts.InitializeAsync();
    public async ValueTask DisposeAsync()
    {
        try
        {
            _userManager.Dispose();
        }
        finally
        {
            await _accounts.DisposeAsync();
        }
    }

    private const string TenantId = "acme";

    private readonly UserManager<GhaylUser> _userManager;
    private readonly IJobService _jobService;
    private readonly IMailService _mailService;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenantAccessor;

    public UserPasswordServiceTests()
    {
        _userManager = Substitute.For<UserManager<GhaylUser>>(
            Substitute.For<IUserStore<GhaylUser>>(), null, null, null, null, null, null, null, null);
        _jobService = Substitute.For<IJobService>();
        _mailService = Substitute.For<IMailService>();
        _tenantAccessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();

        var mtContext = Substitute.For<IMultiTenantContext<AppTenantInfo>>();
        mtContext.TenantInfo.Returns(new AppTenantInfo(TenantId, TenantId, "Acme"));
        _tenantAccessor.MultiTenantContext.Returns(mtContext);

        // The mail job is enqueued as an expression; compile + invoke it so the captured MailRequest
        // reaches the (mocked) mail service exactly as production would build it.
        _jobService.Enqueue(Arg.Any<Expression<Func<Task>>>())
            .Returns(ci =>
            {
                ci.Arg<Expression<Func<Task>>>().Compile().Invoke();
                return "job-1";
            });
        _mailService.SendAsync(Arg.Any<MailRequest>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
    }

    private UserPasswordService CreateSut() =>
        new(_userManager, _accounts.Database, _jobService, _mailService, _tenantAccessor, null!, null!);

    private MailRequest CaptureSentMail()
    {
        var call = _mailService.ReceivedCalls().Single();
        return (MailRequest)call.GetArguments()[0]!;
    }

    [Fact]
    public async Task ForgotPasswordAsync_Should_BuildResetLink_WithSingleSlash_Tenant_AndEncodedEmail()
    {
        // Arrange — trailing slash on the origin (as Uri.ToString() produces for a host-only URL) and an
        // email with reserved characters ('+', '@') to exercise all three defects at once.
        const string email = "marcelo+reset@example.test";
        var user = new GhaylUser { Email = email, UserName = email };
        await _accounts.BindAsync(_userManager, user);
        _userManager.GeneratePasswordResetTokenAsync(user).Returns("raw-token");

        var sut = CreateSut();

        // Act
        await sut.ForgotPasswordAsync(email, "https://appbase.example.test/", CancellationToken.None);

        // Assert — the link is asserted on the text/plain alternative, which carries the URL verbatim.
        // The HTML part necessarily escapes '&' as '&amp;' (see the anchor test below).
        var body = CaptureSentMail().TextBody!;
        body.ShouldContain("https://appbase.example.test/reset-password?");
        body.ShouldNotContain("//reset-password");                       // defect 3: no double slash
        body.ShouldContain($"&tenant={TenantId}");                       // defect 4: tenant present
        // defect 5: reserved chars are encoded — '+' must become %2B (an unencoded '+' would decode to a
        // space). '@' is left as-is, which is valid in a query component per RFC 3986 (QueryHelpers encodes
        // only what is required, matching GetEmailVerificationUriAsync).
        body.ShouldContain("email=marcelo%2Breset");
        body.ShouldNotContain("email=marcelo+reset");                    // raw '+' must not leak
    }

    [Fact]
    public async Task ForgotPasswordAsync_Should_SendTheLinkAsAnAnchor_Not_BareText()
    {
        // Arrange — the body travels as text/html (BodyBuilder.HtmlBody / SendGrid htmlContent), and most
        // clients do not auto-link a bare URL inside an HTML part: it reaches the user as dead text.
        const string email = "operator@example.test";
        var user = new GhaylUser { Email = email, UserName = email };
        await _accounts.BindAsync(_userManager, user);
        _userManager.GeneratePasswordResetTokenAsync(user).Returns("raw-token");

        var sut = CreateSut();

        // Act
        await sut.ForgotPasswordAsync(email, "https://adminbase.example.test", CancellationToken.None);

        // Assert
        var html = CaptureSentMail().Body!;
        html.ShouldContain("<a href=\"https://adminbase.example.test/reset-password?");
        // Inside HTML the query separator must be the entity, or the parser eats the following parameter.
        html.ShouldContain("&amp;tenant=");
        html.ShouldNotContain("&tenant=");
    }

    [Fact]
    public async Task ForgotPasswordAsync_Should_SendATextAlternative_AlongsideTheHtml()
    {
        // Arrange — HTML-only mail leaves text-only clients with nothing and scores worse with spam filters.
        const string email = "operator@example.test";
        var user = new GhaylUser { Email = email, UserName = email };
        await _accounts.BindAsync(_userManager, user);
        _userManager.GeneratePasswordResetTokenAsync(user).Returns("raw-token");

        var sut = CreateSut();

        // Act
        await sut.ForgotPasswordAsync(email, "https://adminbase.example.test", CancellationToken.None);

        // Assert
        var mail = CaptureSentMail();
        mail.TextBody.ShouldNotBeNullOrWhiteSpace();
        mail.TextBody.ShouldContain("https://adminbase.example.test/reset-password?");
        mail.TextBody.ShouldNotContain("<a ");
        mail.TextBody.ShouldNotContain("&amp;");
    }

    [Fact]
    public async Task Password_recovery_does_not_issue_tokens_or_jobs_for_a_different_tenant()
    {
        const string email = "foreign@example.test";
        var ct = TestContext.Current.CancellationToken;
        await using var other = _accounts.OpenOtherTenant();
        other.Users.Add(new GhaylUser
        {
            Id = "different", Email = email, NormalizedEmail = email.ToUpperInvariant(),
            UserName = "different", NormalizedUserName = "DIFFERENT", EmailConfirmed = true, IsActive = true,
        });
        await other.SaveChangesAsync(ct);
        await _accounts.BindAsync(_userManager);
        await CreateSut().ForgotPasswordAsync(email, "https://appbase.example.test/", ct);
        await _userManager.DidNotReceive().GeneratePasswordResetTokenAsync(Arg.Any<GhaylUser>());
        _jobService.DidNotReceive().Enqueue(Arg.Any<Expression<Func<Task>>>());
    }

    [Fact]
    public async Task ForgotPasswordAsync_Should_NotEnqueueMail_When_UserIsUnknown()
    {
        // Arrange — anti-enumeration: unknown user silently no-ops (no mail), still a 200 upstream.
        await _accounts.BindAsync(_userManager);
        var sut = CreateSut();

        // Act
        await sut.ForgotPasswordAsync("ghost@example.test", "https://appbase.example.test/", CancellationToken.None);

        // Assert
        _jobService.DidNotReceive().Enqueue(Arg.Any<Expression<Func<Task>>>());
    }
}
