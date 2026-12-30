using System.Globalization;
using System.Net;
using System.Text;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Eventing.Outbox;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using GhaylStack.Modules.Identity.Services;
using Identity.Tests.Support;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using NSubstitute;

namespace Identity.Tests.Services;

public sealed class ConfirmationFailureTests
{
    [Theory]
    [InlineData("en-US", "An error occurred while confirming the email address.")]
    [InlineData("ar-OM", "حدث خطأ أثناء تأكيد عنوان البريد الإلكتروني.")]
    public async Task BadCodesLeaveNoAccountDataInTheError(string language, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var accounts = new ScopedAccountStore("root");
        await accounts.InitializeAsync();
        var subject = new GhaylUser { Id = "pending", Email = "pending@example.invalid", UserName = "pending" };
        using var identities = Substitute.For<UserManager<GhaylUser>>(
            Substitute.For<IUserStore<GhaylUser>>(), null, null, null, null, null, null, null, null);
        await accounts.BindAsync(identities, subject);
        identities.ConfirmEmailAsync(subject, "expired").Returns(IdentityResult.Failed(new IdentityError()));
        var context = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        context.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(new AppTenantInfo("root", "root")));
        using var services = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider();
        var localizer = services.GetRequiredService<IStringLocalizer<IdentityResources>>();
        var sut = new UserRegistrationService(identities, accounts.Database, Substitute.For<IJobService>(),
            Substitute.For<IMailService>(), context, Substitute.For<IOutboxStore>(), localizer);
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            foreach (var input in new[] { "%%", WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes("expired")) })
            {
                var failure = await Assert.ThrowsAsync<CustomException>(
                    () => sut.ConfirmEmailAsync(subject.Id, input, "root", ct));
                Assert.Equal(HttpStatusCode.BadRequest, failure.StatusCode);
                Assert.Equal("Identity.EmailConfirmationFailedFor", failure.MessageKey);
                Assert.Equal(typeof(IdentityResources), failure.ResourceSource);
                Assert.Equal(expected, failure.Message);
                Assert.Empty(failure.MessageArgs);
                Assert.Empty(failure.ErrorMessages);
                Assert.False(subject.EmailConfirmed);
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
