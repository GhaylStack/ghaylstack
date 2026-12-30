using System.Globalization;
using System.Linq.Expressions;
using System.Net;
using System.Text;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using NSubstitute;
using Xunit;

namespace Identity.Tests.Services;

public sealed class UserConfirmationBoundaryTests : IAsyncLifetime
{
    private const string Address = "confirmation@example.invalid";
    private const string Origin = "https://accounts.example.invalid";
    private const string Number = "+12025550127";
    private const string Token = "تأكيد?&+=/🍃";
    private const string AccountId = "confirmation-subject";
    private readonly ScopedAccountStore _store = new("acme");
    private readonly UserManager<GhaylUser> _manager = RegistrationBoundaryChecks.NewManager();
    private readonly IJobService _jobs = Substitute.For<IJobService>();
    private readonly IMailService _mail = Substitute.For<IMailService>();
    private readonly IOutboxStore _outbox = Substitute.For<IOutboxStore>();
    private readonly ServiceProvider _services = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
    private IStringLocalizer<IdentityResources> Localizer =>
        _services.GetRequiredService<IStringLocalizer<IdentityResources>>();
    private UserRegistrationService Service =>
        new(_manager, _store.Database, _jobs, _mail, _store.Selection, _outbox, Localizer);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string Code => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(Token));

    public async ValueTask InitializeAsync()
    {
        await _store.InitializeAsync().ConfigureAwait(false);
        await _store.BindAsync(_manager).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        _manager.Dispose();
        await _services.DisposeAsync().ConfigureAwait(false);
        await _store.DisposeAsync().ConfigureAwait(false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AdministratorConfirmationIsIdempotent(bool alreadyConfirmed)
    {
        var user = await SeedAsync(emailConfirmed: alreadyConfirmed);
        _manager.UpdateAsync(Arg.Any<GhaylUser>()).Returns(async call =>
        {
            var updated = call.Arg<GhaylUser>();
            Assert.Equal(AccountId, updated.Id);
            Assert.True(updated.EmailConfirmed);
            await _store.Database.SaveChangesAsync(Ct).ConfigureAwait(false);
            return IdentityResult.Success;
        });

        var service = Service;
        await service.AdminConfirmEmailAsync(user.Id, Ct);
        Assert.True((await _store.Database.Users.AsNoTracking().SingleAsync(Ct)).EmailConfirmed);
        await service.AdminConfirmEmailAsync(user.Id, Ct);

        await _manager.Received(alreadyConfirmed ? 0 : 1).UpdateAsync(Arg.Any<GhaylUser>());
        Assert.True((await _store.Database.Users.AsNoTracking().SingleAsync(Ct)).EmailConfirmed);
        await AssertNoDeliveryAsync();
    }

    [Fact]
    public async Task FailedAdministratorUpdateRestoresTrackedFlagAndPreservesOrderedDescriptions()
    {
        var user = await SeedAsync();
        _manager.UpdateAsync(Arg.Any<GhaylUser>()).Returns(call =>
        {
            var account = call.Arg<GhaylUser>();
            Assert.Same(user, account);
            Assert.True(account.EmailConfirmed);
            return IdentityResult.Failed(
                new IdentityError { Description = "first issue" }, new IdentityError { Description = "second issue" });
        });

        await RegistrationBoundaryChecks.ErrorAsync(
            () => Service.AdminConfirmEmailAsync(user.Id, Ct), "Identity.EmailConfirmationFailedWithErrors",
            Address, "first issue; second issue");

        await _manager.Received(1).UpdateAsync(Arg.Is<GhaylUser>(u => u.Id == user.Id));
        Assert.False(user.EmailConfirmed);
        Assert.False((await _store.Database.Users.AsNoTracking().SingleAsync(Ct)).EmailConfirmed);
        await AssertNoDeliveryAsync();
    }

    [Theory]
    [InlineData("admin", "absent")]
    [InlineData("admin", "foreign")]
    [InlineData("admin", "blank")]
    [InlineData("resend", "absent")]
    [InlineData("resend", "foreign")]
    [InlineData("resend", "blank")]
    public async Task AdministratorActionsRejectInaccessibleOrAddresslessUsers(string operation, string subject)
    {
        await ArrangeSubjectAsync(subject);
        Task Act() => operation == "admin"
            ? Service.AdminConfirmEmailAsync(AccountId, Ct)
            : Service.ResendConfirmationEmailAsync(AccountId, Origin, Ct);

        if (subject == "blank")
        {
            await RegistrationBoundaryChecks.ErrorAsync(Act, "Identity.EmailConfirmationError");
        }
        else
        {
            var error = await Assert.ThrowsAsync<NotFoundException>(Act);
            RegistrationBoundaryChecks.Descriptor(error, 404, "Identity.UserNotFoundById", AccountId);
        }

        await AssertNoMutationAsync();
        await AssertNoDeliveryAsync();
        if (subject == "foreign")
        {
            await using var other = _store.OpenOtherTenant();
            Assert.False((await other.Users.AsNoTracking().SingleAsync(Ct)).EmailConfirmed);
        }
    }

    [Fact]
    public async Task ResendRejectsAlreadyConfirmedAddress()
    {
        await SeedAsync(emailConfirmed: true);
        await RegistrationBoundaryChecks.ErrorAsync(
            () => Service.ResendConfirmationEmailAsync(AccountId, Origin, Ct), "Identity.EmailAlreadyConfirmed", Address);
        await AssertNoMutationAsync();
        await AssertNoDeliveryAsync();
    }

    [Theory]
    [InlineData("http://accounts.example.invalid")]
    [InlineData(Origin + "/nested")]
    [InlineData(Origin + "?query=1")]
    [InlineData(Origin + "#fragment")]
    public async Task ResendValidatesOriginBeforeGeneratingToken(string origin)
    {
        await SeedAsync();
        await Assert.ThrowsAsync<ArgumentException>("value", () => Service.ResendConfirmationEmailAsync(AccountId, origin, Ct));
        await AssertNoMutationAsync();
        await AssertNoDeliveryAsync();
    }

    [Fact]
    public async Task ResendDefersOneMessageWithEquivalentHtmlAndPlainConfirmationLinks()
    {
        await SeedAsync();
        _manager.GenerateEmailConfirmationTokenAsync(Arg.Any<GhaylUser>()).Returns(Token);
        _jobs.Enqueue(Arg.Any<string>(), Arg.Any<Expression<Func<Task>>>()).Returns("synthetic-job");
        _mail.SendAsync(Arg.Any<MailRequest>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        await Service.ResendConfirmationEmailAsync(AccountId, Origin, Ct);

        await _manager.Received(1).GenerateEmailConfirmationTokenAsync(Arg.Any<GhaylUser>());
        await _manager.Received().GenerateEmailConfirmationTokenAsync(Arg.Is<GhaylUser>(u => u.Id == AccountId));
        Assert.Empty(_mail.ReceivedCalls());
        var job = Assert.Single(_jobs.ReceivedCalls());
        Assert.Equal(nameof(IJobService.Enqueue), job.GetMethodInfo().Name);
        Assert.Equal("email", job.GetArguments()[0]);
        var action = Assert.IsAssignableFrom<Expression<Func<Task>>>(job.GetArguments()[1]);
        await action.Compile()();

        var send = Assert.Single(_mail.ReceivedCalls());
        Assert.Equal(nameof(IMailService.SendAsync), send.GetMethodInfo().Name);
        Assert.Equal(CancellationToken.None, send.GetArguments()[1]);
        var message = Assert.IsType<MailRequest>(send.GetArguments()[0]);
        Assert.Equal(Address, Assert.Single(message.To));
        Assert.Empty(message.Cc ?? []);
        Assert.Empty(message.Bcc ?? []);
        Assert.Equal("Confirm Your Email Address", message.Subject);
        Assert.NotNull(message.TextBody);
        Assert.NotNull(message.Body);
        var link = PlainLink(message.TextBody);
        var escaped = WebUtility.HtmlEncode(link);
        Assert.True(message.Body.Contains($"href=\"{escaped}\"", StringComparison.Ordinal) ||
            message.Body.Contains($"href='{escaped}'", StringComparison.Ordinal));
        var uri = new Uri(link);
        Assert.Equal(Origin, uri.GetLeftPart(UriPartial.Authority));
        Assert.Equal("/confirm-email", uri.AbsolutePath);
        Assert.Empty(uri.Fragment);
        var query = QueryHelpers.ParseQuery(uri.Query);
        Assert.Equal(["code", "tenant", "userId"], query.Keys.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(AccountId, Assert.Single(query["userId"]));
        Assert.Equal("acme", Assert.Single(query["tenant"]));
        Assert.Equal(Code, Assert.Single(query["code"]));
        await AssertNoMutationAsync();
        Assert.False((await _store.Database.Users.AsNoTracking().SingleAsync(Ct)).EmailConfirmed);
        Assert.Empty(_outbox.ReceivedCalls());
    }

    [Fact]
    public async Task CancellationDuringTokenGenerationStopsResend()
    {
        await SeedAsync();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        _manager.GenerateEmailConfirmationTokenAsync(Arg.Any<GhaylUser>()).Returns(_ =>
        {
            caller.Cancel();
            return Token;
        });

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => Service.ResendConfirmationEmailAsync(AccountId, Origin, caller.Token));

        Assert.Equal(caller.Token, error.CancellationToken);
        await _manager.Received(1).GenerateEmailConfirmationTokenAsync(Arg.Any<GhaylUser>());
        Assert.Empty(_jobs.ReceivedCalls());
        Assert.Empty(_mail.ReceivedCalls());
        Assert.Empty(_outbox.ReceivedCalls());
        await AssertNoMutationAsync();
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("ar-OM")]
    public async Task PhoneConfirmationPassesDecodedTokenAndFormatsLocalizedNumber(string culture)
    {
        await SeedAsync();
        _manager.ChangePhoneNumberAsync(Arg.Any<GhaylUser>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(IdentityResult.Success);
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            var result = await Service.ConfirmPhoneNumberAsync(AccountId, Code, Ct);
            var expected = Localizer["Identity.PhoneConfirmed", Number];
            Assert.False(expected.ResourceNotFound);
            Assert.Contains(Number, result, StringComparison.Ordinal);
            Assert.Equal(expected.Value, result);
            if (culture == "ar-OM")
            {
                Assert.Contains(result, character => character is >= '\u0600' and <= '\u06ff');
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUiCulture;
            CultureInfo.CurrentCulture = previousCulture;
        }

        await _manager.Received(1).ChangePhoneNumberAsync(Arg.Any<GhaylUser>(), Arg.Any<string>(), Arg.Any<string>());
        await _manager.Received().ChangePhoneNumberAsync(Arg.Is<GhaylUser>(u => u.Id == AccountId), Number, Token);
        await AssertNoDeliveryAsync();
    }

    [Theory]
    [InlineData("absent")]
    [InlineData("foreign")]
    [InlineData("confirmed")]
    [InlineData("blank")]
    public async Task PhoneConfirmationRequiresUnconfirmedLocalNumber(string subject)
    {
        await ArrangeSubjectAsync(subject, phone: true);
        await RegistrationBoundaryChecks.ErrorAsync(
            () => Service.ConfirmPhoneNumberAsync(AccountId, Code, Ct), "Identity.PhoneConfirmationError");
        await AssertNoMutationAsync();
        await AssertNoDeliveryAsync();
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("%%%")]
    [InlineData("YQ==")]
    [InlineData("YR")]
    [InlineData("_w")]
    [InlineData(null)]
    public async Task PhoneFailuresHideMalformedCodesAndManagerDetails(string? invalid)
    {
        await SeedAsync();
        var supplied = invalid ?? Code;
        const string detail = "synthetic validation detail";
        _manager.ChangePhoneNumberAsync(Arg.Any<GhaylUser>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns(IdentityResult.Failed(new IdentityError { Description = detail }));

        var error = await RegistrationBoundaryChecks.ErrorAsync(
            () => Service.ConfirmPhoneNumberAsync(AccountId, supplied, Ct), "Identity.PhoneConfirmationFailedFor", Number);

        RegistrationBoundaryChecks.Excludes(error, detail);
        if (!string.IsNullOrWhiteSpace(supplied))
        {
            RegistrationBoundaryChecks.Excludes(error, supplied);
        }
        await _manager.Received(invalid is null ? 1 : 0)
            .ChangePhoneNumberAsync(Arg.Any<GhaylUser>(), Arg.Any<string>(), Arg.Any<string>());
        if (invalid is null)
        {
            await _manager.Received().ChangePhoneNumberAsync(Arg.Is<GhaylUser>(u => u.Id == AccountId), Number, Token);
        }
        await AssertNoDeliveryAsync();
    }

    [Theory]
    [InlineData("tenant-case")]
    [InlineData("absent")]
    [InlineData("foreign")]
    [InlineData("confirmed")]
    [InlineData("blank")]
    public async Task EmailConfirmationRequiresExactTenantAndUnconfirmedLocalAddress(string subject)
    {
        await ArrangeSubjectAsync(subject);
        if (subject == "tenant-case")
        {
            await RegistrationBoundaryChecks.InvalidTenantAsync(() => Service.ConfirmEmailAsync(AccountId, Code, "ACME", Ct));
        }
        else
        {
            await RegistrationBoundaryChecks.ErrorAsync(
                () => Service.ConfirmEmailAsync(AccountId, Code, "acme", Ct), "Identity.EmailConfirmationError");
        }
        await AssertNoMutationAsync();
        await AssertNoDeliveryAsync();
    }

    [Theory]
    [InlineData("admin", false)]
    [InlineData("admin", true)]
    [InlineData("resend", false)]
    [InlineData("resend", true)]
    [InlineData("phone", false)]
    [InlineData("phone", true)]
    [InlineData("email", false)]
    [InlineData("email", true)]
    public async Task ConfirmationStopsBeforeChangesWhenCancelledOrSelectionDiffers(string operation, bool mismatch)
    {
        await SeedAsync(foreign: mismatch);
        await using var other = _store.OpenOtherTenant();
        var service = mismatch
            ? new UserRegistrationService(_manager, other, _jobs, _mail, _store.Selection, _outbox, Localizer)
            : Service;
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        Task Act() => operation switch
        {
            "admin" => service.AdminConfirmEmailAsync(AccountId, caller.Token),
            "resend" => service.ResendConfirmationEmailAsync(AccountId, Origin, caller.Token),
            "phone" => service.ConfirmPhoneNumberAsync(AccountId, Code, caller.Token),
            "email" => service.ConfirmEmailAsync(AccountId, Code, "acme", caller.Token),
            _ => throw new InvalidOperationException("Unknown confirmation operation.")
        };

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
        await AssertNoMutationAsync();
        await AssertNoDeliveryAsync();
    }

    private static string PlainLink(string body)
    {
        var start = body.IndexOf(Origin + "/confirm-email?", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = body.IndexOfAny([' ', '\t', '\n', '\r', '<', '>', '"'], start);
        return end == -1 ? body[start..] : body[start..end];
    }

    private async Task ArrangeSubjectAsync(string subject, bool phone = false)
    {
        if (subject != "absent")
        {
            await SeedAsync(
                foreign: subject == "foreign",
                blankEmail: !phone && subject == "blank",
                blankPhone: phone && subject == "blank",
                emailConfirmed: !phone && subject == "confirmed",
                phoneConfirmed: phone && subject == "confirmed").ConfigureAwait(false);
        }
    }

    private async Task<GhaylUser> SeedAsync(
        bool foreign = false, bool blankEmail = false, bool blankPhone = false,
        bool emailConfirmed = false, bool phoneConfirmed = false)
    {
        var user = new GhaylUser
        {
            Id = AccountId,
            UserName = "confirmation",
            NormalizedUserName = "CONFIRMATION",
            Email = blankEmail ? " " : Address,
            NormalizedEmail = blankEmail ? " " : Address.ToUpperInvariant(),
            PhoneNumber = blankPhone ? " " : Number,
            EmailConfirmed = emailConfirmed,
            PhoneNumberConfirmed = phoneConfirmed,
            IsActive = true
        };
        if (foreign)
        {
            var other = _store.OpenOtherTenant();
            await using var scope = other.ConfigureAwait(false);
            other.Users.Add(user);
            await other.SaveChangesAsync(Ct).ConfigureAwait(false);
        }
        else
        {
            _store.Database.Users.Add(user);
            await _store.Database.SaveChangesAsync(Ct).ConfigureAwait(false);
        }
        return user;
    }

    private async Task AssertNoMutationAsync()
    {
        await _manager.DidNotReceive().UpdateAsync(Arg.Any<GhaylUser>()).ConfigureAwait(false);
        await _manager.DidNotReceive().ChangePhoneNumberAsync(
            Arg.Any<GhaylUser>(), Arg.Any<string>(), Arg.Any<string>()).ConfigureAwait(false);
        await _manager.DidNotReceive().ConfirmEmailAsync(Arg.Any<GhaylUser>(), Arg.Any<string>()).ConfigureAwait(false);
    }

    private async Task AssertNoDeliveryAsync()
    {
        await _manager.DidNotReceive().GenerateEmailConfirmationTokenAsync(Arg.Any<GhaylUser>()).ConfigureAwait(false);
        await _manager.DidNotReceive().CreateAsync(Arg.Any<GhaylUser>()).ConfigureAwait(false);
        await _manager.DidNotReceive().CreateAsync(Arg.Any<GhaylUser>(), Arg.Any<string>()).ConfigureAwait(false);
        Assert.Empty(_jobs.ReceivedCalls());
        Assert.Empty(_mail.ReceivedCalls());
        Assert.Empty(_outbox.ReceivedCalls());
    }
}

internal static class RegistrationBoundaryChecks
{
    internal static UserManager<GhaylUser> NewManager() =>
        Substitute.For<UserManager<GhaylUser>>(Substitute.For<IUserStore<GhaylUser>>(),
            null, null, null, null, null, null, null, null);

    internal static async Task<CustomException> ErrorAsync(Func<Task> operation, string key, params object[] arguments)
    {
        var error = await Assert.ThrowsAnyAsync<CustomException>(operation).ConfigureAwait(false);
        Descriptor(error, 400, key, arguments);
        return error;
    }

    internal static void Descriptor(CustomException error, int status, string key, params object[] arguments)
    {
        Assert.Equal(status, (int)error.StatusCode);
        Assert.Equal(key, error.MessageKey);
        Assert.Equal(typeof(IdentityResources), error.ResourceSource);
        Assert.Equal(arguments, error.MessageArgs ?? []);
    }

    internal static async Task InvalidTenantAsync(Func<Task> operation)
    {
        var error = await Assert.ThrowsAsync<UnauthorizedException>(operation).ConfigureAwait(false);
        Assert.Equal(401, (int)error.StatusCode);
        Assert.Equal("Error.InvalidTenant", error.MessageKey);
        Assert.Equal(typeof(SharedResources), error.ResourceSource);
    }

    internal static void Excludes(CustomException error, string text)
    {
        Assert.DoesNotContain(text, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(error.ErrorMessages ?? [], message => message.Contains(text, StringComparison.Ordinal));
    }
}
