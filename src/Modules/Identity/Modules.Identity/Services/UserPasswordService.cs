using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using System.Text.Encodings.Web;
using System.Text;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Services;

internal sealed class UserPasswordService(
    UserManager<GhaylUser> userManager,
    IdentityDbContext db,
    IJobService jobService,
    IMailService mailService,
    IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
    IPasswordHistoryService passwordHistoryService,
    IPasswordExpiryService passwordExpiryService) : IUserPasswordService
{
    public async Task ForgotPasswordAsync(string email, string origin, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string tenant = AccountWrites.Tenant(multiTenantContextAccessor, db);
        var frontend = AccountLinks.Origin(origin);
        if (string.IsNullOrWhiteSpace(email))
        {
            return;
        }

        var user = await ByEmailAsync(email, tenant, cancellationToken).ConfigureAwait(false);
        if (user is null || string.IsNullOrWhiteSpace(user.Email))
        {
            return;
        }

        var token = await userManager.GeneratePasswordResetTokenAsync(user).ConfigureAwait(false);
        string url = QueryHelpers.AddQueryString(new Uri(frontend, "/reset-password").AbsoluteUri,
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["token"] = AccountLinks.Encode(token),
                ["email"] = user.Email,
                [MultitenancyConstants.Identifier] = tenant,
            });

        var mail = AccountLinks.Message(user.Email, "Reset Password", url);
        cancellationToken.ThrowIfCancellationRequested();
        jobService.Enqueue(() => mailService.SendAsync(mail, CancellationToken.None));
    }

    public async Task ResetPasswordAsync(
        string email, string password, string token, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string tenant = AccountWrites.Tenant(multiTenantContextAccessor, db);
        var user = await ByEmailAsync(email, tenant, cancellationToken).ConfigureAwait(false)
            ?? throw new NotFoundException().Localized<IdentityResources>("Identity.UserNotFound");
        if (string.IsNullOrWhiteSpace(user.Email) || !AccountLinks.TryDecode(token, out var decoded))
        {
            throw AccountScope.ErrorResettingPassword();
        }

        await ReplaceAsync(user, tenant, password, decoded, wasReset: true, cancellationToken).ConfigureAwait(false);
    }

    public async Task ChangePasswordAsync(
        string password, string newPassword, string confirmNewPassword, string userId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string tenant = AccountWrites.Tenant(multiTenantContextAccessor, db);
        if (!string.Equals(newPassword, confirmNewPassword, StringComparison.Ordinal))
        {
            throw AccountScope.PasswordsDoNotMatch();
        }

        // The authenticated command supplies its subject. Identity still verifies the current password.
        var user = await AccountScope.Users(userManager, tenant)
            .SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken)
            .ConfigureAwait(false) ?? throw new NotFoundException().Localized<IdentityResources>("Identity.UserNotFound");
        await ReplaceAsync(user, tenant, newPassword, password, wasReset: false, cancellationToken)
            .ConfigureAwait(false);
    }

    private Task<GhaylUser?> ByEmailAsync(string email, string tenant, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return Task.FromResult<GhaylUser?>(null);
        }

        var normalized = userManager.NormalizeEmail(email);
        return AccountScope.Users(userManager, tenant)
            .SingleOrDefaultAsync(user => user.NormalizedEmail == normalized, cancellationToken);
    }

    private async Task ReplaceAsync(
        GhaylUser user, string tenant, string newPassword, string proof, bool wasReset,
        CancellationToken cancellationToken)
    {
        static CustomException Failure(bool reset) =>
            reset ? AccountScope.ErrorResettingPassword() : AccountScope.FailedToChangePassword();
        if (await passwordHistoryService.IsPasswordInHistoryAsync(user.Id, newPassword, cancellationToken)
            .ConfigureAwait(false))
        {
            throw Failure(wasReset);
        }

        await AccountWrites.ExecuteAsync(db, async token =>
        {
            token.ThrowIfCancellationRequested();
            var change = wasReset
                ? await userManager.ResetPasswordAsync(user, proof, newPassword).ConfigureAwait(false)
                : await userManager.ChangePasswordAsync(user, proof, newPassword).ConfigureAwait(false);
            if (!change.Succeeded)
            {
                throw Failure(wasReset);
            }

            user.RecordPasswordChanged(wasReset, tenant);
            user.RefreshToken = null;
            user.RefreshTokenExpiryTime = DateTime.UnixEpoch;
            await passwordExpiryService.UpdateLastPasswordChangeDateAsync(user.Id, token).ConfigureAwait(false);
            await passwordHistoryService.SavePasswordHistoryAsync(user.Id, token).ConfigureAwait(false);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }
}

internal static class AccountWrites
{
    internal static string Tenant(IMultiTenantContextAccessor<AppTenantInfo> accessor, IdentityDbContext db)
    {
        string tenant = AccountScope.RequireTenant(accessor.MultiTenantContext.TenantInfo?.Id);
        return db.TenantInfo?.Id == tenant ? tenant : throw new UnauthorizedException().Localized<SharedResources>("Error.InvalidTenant");
    }

    internal static async Task ExecuteAsync(
        IdentityDbContext db, Func<CancellationToken, Task> write, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null ||
            System.Transactions.Transaction.Current is not null)
        {
            await write(cancellationToken).ConfigureAwait(false);
            return;
        }

        // Let the provider retry opening the transaction. Once the write starts, an outbox delivery
        // or an ambiguous commit may have succeeded, so propagate the original error outside the strategy.
        var strategy = db.Database.CreateExecutionStrategy();
        var failure = await strategy.ExecuteAsync(async token =>
        {
            var transaction = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
            try
            {
                await using (transaction.ConfigureAwait(false))
                {
                    await write(token).ConfigureAwait(false);
                    await transaction.CommitAsync(token).ConfigureAwait(false);
                }

                return null;
            }
            catch (Exception error)
            {
                return ExceptionDispatchInfo.Capture(error);
            }
        }, cancellationToken).ConfigureAwait(false);
        failure?.Throw();
    }
}

internal static class AccountLinks
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    // Host authorization is performed by the caller's frontend origin resolver.
    internal static bool TryOrigin(string? value, [NotNullWhen(true)] out Uri? origin) =>
        Uri.TryCreate(value, UriKind.Absolute, out origin) && origin.IsWellFormedOriginalString() &&
        (origin.Scheme == Uri.UriSchemeHttps || (origin.Scheme == Uri.UriSchemeHttp && origin.IsLoopback)) &&
        origin.UserInfo.Length == 0 && origin.Query.Length == 0 && origin.Fragment.Length == 0 &&
        origin.AbsolutePath == "/" && !value.Contains('\\', StringComparison.Ordinal);

    internal static Uri Origin(string value) => TryOrigin(value, out var origin)
        ? origin
        : throw new ArgumentException("Expected a resolved frontend origin.", nameof(value));

    internal static string Encode(string token) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(token));

    internal static bool TryDecode(string value, [NotNullWhen(true)] out string? token)
    {
        token = null;
        if (string.IsNullOrWhiteSpace(value) || !Base64Url.IsValid(value))
        {
            return false;
        }

        try
        {
            var bytes = Base64Url.DecodeFromChars(value);
            if (Base64Url.EncodeToString(bytes) != value)
            {
                return false;
            }

            token = StrictUtf8.GetString(bytes);
            return token.Length != 0;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    internal static MailRequest Message(string recipient, string subject, string url)
    {
        var encoder = HtmlEncoder.Default;
        string html = $"<p><a href=\"{encoder.Encode(url)}\">{encoder.Encode(subject)}</a></p>";
        return new MailRequest([recipient], subject, body: html, textBody: $"{subject}\n{url}");
    }
}
