using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Identity.Services;

internal sealed class PasswordExpiryService(
    UserManager<GhaylUser> userManager,
    IOptions<PasswordPolicyOptions> passwordPolicyOptions,
    TimeProvider timeProvider) : IPasswordExpiryService
{
    public async Task<bool> IsPasswordExpiredAsync(string userId, CancellationToken cancellationToken = default) =>
        (await GetPasswordExpiryStatusAsync(userId, cancellationToken).ConfigureAwait(false)).IsExpired;

    public async Task<int> GetDaysUntilExpiryAsync(string userId, CancellationToken cancellationToken = default) =>
        (await GetPasswordExpiryStatusAsync(userId, cancellationToken).ConfigureAwait(false)).DaysUntilExpiry;

    public async Task<bool> IsPasswordExpiringWithinWarningPeriodAsync(
        string userId, CancellationToken cancellationToken = default) =>
        (await GetPasswordExpiryStatusAsync(userId, cancellationToken).ConfigureAwait(false))
            .IsExpiringWithinWarningPeriod;

    public async Task<PasswordExpiryStatusDto> GetPasswordExpiryStatusAsync(
        string userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var policy = passwordPolicyOptions.Value;
        var account = policy.EnforcePasswordExpiry
            ? await userManager.FindByIdAsync(userId).ConfigureAwait(false)
            : null;
        cancellationToken.ThrowIfCancellationRequested();
        DateTime? changed = account?.LastPasswordChangeDate;

        if (changed is null)
        {
            return new PasswordExpiryStatusDto { DaysUntilExpiry = int.MaxValue };
        }

        var expires = changed.Value.AddDays(policy.PasswordExpiryDays);
        var remaining = expires - timeProvider.GetUtcNow().UtcDateTime;
        // TimeSpan.Days truncates toward zero. Part of an overdue day can still be in the warning window.
        return new PasswordExpiryStatusDto
        {
            ExpiryDate = expires,
            DaysUntilExpiry = remaining.Days,
            IsExpired = remaining < TimeSpan.Zero,
            IsExpiringWithinWarningPeriod = remaining.Days >= 0 && remaining.Days <= policy.PasswordExpiryWarningDays,
        };
    }

    public async Task UpdateLastPasswordChangeDateAsync(
        string userId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var account = await userManager.FindByIdAsync(userId).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (account is null)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var previous = account.LastPasswordChangeDate;
        account.LastPasswordChangeDate = timeProvider.GetUtcNow().UtcDateTime;
        var updated = await userManager.UpdateAsync(account).ConfigureAwait(false);
        if (!updated.Succeeded)
        {
            account.LastPasswordChangeDate = previous;
            throw AccountScope.FailedToChangePassword();
        }
    }
}
