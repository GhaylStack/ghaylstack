using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Data;
using GhaylStack.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Identity.Services;

internal sealed class PasswordHistoryService(
    IdentityDbContext db,
    UserManager<GhaylUser> userManager,
    IOptions<PasswordPolicyOptions> passwordPolicyOptions) : IPasswordHistoryService
{
    public async Task<bool> IsPasswordInHistoryAsync(
        string userId, string newPassword, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userId);
        ArgumentNullException.ThrowIfNull(newPassword);
        cancellationToken.ThrowIfCancellationRequested();
        int limit = passwordPolicyOptions.Value.PasswordHistoryCount;
        if (limit <= 0)
        {
            return false;
        }

        var tenant = AccountScope.RequireTenant(db.TenantInfo?.Id);
        var user = await AccountScope.Users(userManager, tenant)
            .SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return false;
        }

        var hashes = await History(tenant, userId).Take(limit).Select(row => row.PasswordHash)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (string hash in hashes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var match = userManager.PasswordHasher.VerifyHashedPassword(user, hash, newPassword);
            if (match is PasswordVerificationResult.Success or PasswordVerificationResult.SuccessRehashNeeded)
            {
                return true;
            }
        }

        return false;
    }

    public async Task SavePasswordHistoryAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userId);
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = AccountScope.RequireTenant(db.TenantInfo?.Id);
        string? hash = await AccountScope.Users(userManager, tenant)
            .Where(user => user.Id == userId)
            .Select(user => user.PasswordHash)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(hash))
        {
            return;
        }

        // The retention policy controls pruning and matching independently of capturing the current hash.
        db.PasswordHistories.Add(PasswordHistory.Create(userId, hash));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await CleanupOldPasswordHistoryAsync(userId, cancellationToken).ConfigureAwait(false);
    }

    public async Task CleanupOldPasswordHistoryAsync(string userId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(userId);
        cancellationToken.ThrowIfCancellationRequested();
        int limit = passwordPolicyOptions.Value.PasswordHistoryCount;
        if (limit <= 0)
        {
            return;
        }

        var tenant = AccountScope.RequireTenant(db.TenantInfo?.Id);
        var expired = History(tenant, userId).Skip(limit);
        if (db.Database.IsRelational())
        {
            await expired.ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var rows = await expired.ToListAsync(cancellationToken).ConfigureAwait(false);
        if (rows.Count > 0)
        {
            db.PasswordHistories.RemoveRange(rows);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private IOrderedQueryable<PasswordHistory> History(string tenant, string userId) =>
        db.PasswordHistories
            .Where(row => row.UserId == userId && EF.Property<string>(row, "TenantId") == tenant)
            .OrderByDescending(row => row.CreatedAt)
            .ThenByDescending(row => row.Id);
}
