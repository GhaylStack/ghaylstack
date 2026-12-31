using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Core.Localization;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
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
        var user = await ByEmailAsync(tenant, email, cancellationToken);
        if (user is null || string.IsNullOrWhiteSpace(user.Email))
        {
            return;
        }

        string recipient = user.Email;
        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var queryEncoder = UrlEncoder.Default;
        string url = frontend.GetLeftPart(UriPartial.Authority) + "/reset-password" +
            "?token=" + queryEncoder.Encode(AccountLinks.Encode(token)) +
            "&email=" + queryEncoder.Encode(recipient) +
            "&tenant=" + queryEncoder.Encode(tenant);
        var message = AccountLinks.Message(recipient, "Reset Password", url);
        cancellationToken.ThrowIfCancellationRequested();
        jobService.Enqueue(() => mailService.SendAsync(message, CancellationToken.None));
    }

    public async Task ResetPasswordAsync(
        string email,
        string password,
        string token,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string tenant = AccountWrites.Tenant(multiTenantContextAccessor, db);
        var user = await ByEmailAsync(tenant, email, cancellationToken)
            ?? throw new NotFoundException("Resource not found.")
                .Localized<IdentityResources>("Identity.UserNotFound");
        if (string.IsNullOrWhiteSpace(user.Email) || !AccountLinks.TryDecode(token, out var proof))
        {
            throw AccountScope.ErrorResettingPassword();
        }

        await ReplaceAsync(tenant, user, proof, password, wasReset: true, cancellationToken);
    }

    public async Task ChangePasswordAsync(
        string password,
        string newPassword,
        string confirmNewPassword,
        string userId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string tenant = AccountWrites.Tenant(multiTenantContextAccessor, db);
        if (!string.Equals(newPassword, confirmNewPassword, StringComparison.Ordinal))
        {
            throw AccountScope.PasswordsDoNotMatch();
        }

        var user = await AccountScope.Users(userManager, tenant)
            .SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken)
            ?? throw new NotFoundException("Resource not found.")
                .Localized<IdentityResources>("Identity.UserNotFound");
        await ReplaceAsync(tenant, user, password, newPassword, wasReset: false, cancellationToken);
    }

    private Task<GhaylUser?> ByEmailAsync(string tenant, string email, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return Task.FromResult<GhaylUser?>(null);
        }

        string? normalized = userManager.NormalizeEmail(email);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return Task.FromResult<GhaylUser?>(null);
        }

        return AccountScope.Users(userManager, tenant)
            .SingleOrDefaultAsync(user => user.NormalizedEmail == normalized, ct);
    }

    private async Task ReplaceAsync(
        string tenant,
        GhaylUser user,
        string proof,
        string proposed,
        bool wasReset,
        CancellationToken cancellationToken)
    {
        if (await passwordHistoryService.IsPasswordInHistoryAsync(user.Id, proposed, cancellationToken))
        {
            throw Failure();
        }

        await AccountWrites.ExecuteAsync(db, async ct =>
        {
            var result = wasReset
                ? await userManager.ResetPasswordAsync(user, proof, proposed)
                : await userManager.ChangePasswordAsync(user, proof, proposed);
            if (!result.Succeeded)
            {
                throw Failure();
            }

            user.RecordPasswordChanged(wasReset, tenant);
            user.RefreshToken = null;
            user.RefreshTokenExpiryTime = DateTime.UnixEpoch;

            await passwordExpiryService.UpdateLastPasswordChangeDateAsync(user.Id, ct);
            await passwordHistoryService.SavePasswordHistoryAsync(user.Id, ct);
            await db.SaveChangesAsync(ct);
        }, cancellationToken);

        CustomException Failure() => wasReset
            ? AccountScope.ErrorResettingPassword()
            : AccountScope.FailedToChangePassword();
    }
}

internal static class AccountWrites
{
    internal static string Tenant(IMultiTenantContextAccessor<AppTenantInfo> accessor, IdentityDbContext db)
    {
        string selected = AccountScope.RequireTenant(accessor.MultiTenantContext?.TenantInfo?.Id);
        if (!string.Equals(selected, db.TenantInfo?.Id, StringComparison.Ordinal))
        {
            throw new UnauthorizedException("Authentication failed.")
                .Localized<SharedResources>("Error.InvalidTenant");
        }

        return selected;
    }

    internal static async Task ExecuteAsync(
        IdentityDbContext db,
        Func<CancellationToken, Task> write,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var database = db.Database;
        if (!database.IsRelational() || database.CurrentTransaction is not null ||
            Transaction.Current is not null || database.GetEnlistedTransaction() is not null)
        {
            await write(cancellationToken);
            return;
        }

        // EF needs the strategy active throughout a manual transaction. Expose only
        // the open failure to it, as even a failed commit may have taken effect.
        ExceptionDispatchInfo? failure = null;
        await database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            var transaction = await database.BeginTransactionAsync(ct);
            try
            {
                await write(ct);
                await transaction.CommitAsync(ct);
            }
            catch (Exception error)
            {
                failure = ExceptionDispatchInfo.Capture(error);
            }
            finally
            {
                try
                {
                    await transaction.DisposeAsync();
                }
                catch (Exception cleanup)
                {
                    failure ??= ExceptionDispatchInfo.Capture(cleanup);
                }
            }
        }, cancellationToken);

        failure?.Throw();
    }
}

internal static class AccountLinks
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static Uri Origin(string value) =>
        TryOrigin(value, out var origin)
            ? origin
            : throw new ArgumentException("Expected a resolved frontend origin.", nameof(value));

    internal static bool TryOrigin(string? value, [NotNullWhen(true)] out Uri? origin)
    {
        origin = null;
        if (string.IsNullOrWhiteSpace(value) ||
            value.Contains('\\', StringComparison.Ordinal) || value.Contains('?', StringComparison.Ordinal) ||
            value.Contains('#', StringComparison.Ordinal) || value.Contains('@', StringComparison.Ordinal) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var candidate) ||
            !candidate.IsWellFormedOriginalString() ||
            (candidate.Scheme != Uri.UriSchemeHttps && !(candidate.Scheme == Uri.UriSchemeHttp && candidate.IsLoopback)) ||
            candidate.Host.Length == 0 || candidate.UserInfo.Length != 0 || candidate.AbsolutePath != "/")
        {
            return false;
        }

        // Uri normalizes dot segments. Also require the supplied path itself to be empty or "/".
        int separator = value.IndexOf("://", StringComparison.Ordinal);
        if (separator != candidate.Scheme.Length)
        {
            return false;
        }

        var authorityAndPath = value.AsSpan(separator + 3);
        int slash = authorityAndPath.IndexOf('/');
        if (slash >= 0 && slash != authorityAndPath.Length - 1)
        {
            return false;
        }

        origin = candidate;
        return true;
    }

    internal static string Encode(string token) => WebEncoders.Base64UrlEncode(StrictUtf8.GetBytes(token));

    internal static bool TryDecode(string value, [NotNullWhen(true)] out string? token)
    {
        token = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        try
        {
            var bytes = WebEncoders.Base64UrlDecode(value);
            if (bytes.Length == 0 || !string.Equals(WebEncoders.Base64UrlEncode(bytes), value, StringComparison.Ordinal))
            {
                return false;
            }

            token = StrictUtf8.GetString(bytes);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    internal static MailRequest Message(string recipient, string subject, string url)
    {
        var html = HtmlEncoder.Default;
        string body = $"<p><a href=\"{html.Encode(url)}\">{html.Encode(subject)}</a></p>";
        return new MailRequest([recipient], subject, body, textBody: subject + "\n" + url);
    }
}
