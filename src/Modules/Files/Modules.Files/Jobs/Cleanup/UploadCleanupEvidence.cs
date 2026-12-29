using System.Globalization;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Services;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Files.Jobs.Cleanup;

/// <summary>A locked row's upload identity. This record is sensitive and confers no authority.</summary>
public sealed record PendingUploadRevision(string TenantId, Guid FileAssetId, string StorageKey, string OwnerType,
    Guid? OwnerId, string CreatedByUserId, DateTime CreatedAtUtc, DateTime? UpdatedAtUtc,
    DateTimeOffset UploadDeadline, long SizeBytes, string ContentType, DateTimeOffset? DeletedOnUtc)
{
    public override string ToString() => nameof(PendingUploadRevision);
}

/// <summary>Only a trusted tenant-scoped authority may attest that no client writer can still publish.</summary>
public interface IUploadCleanupEvidence
{
    ValueTask<bool> IsSettledAsync(PendingUploadRevision revision, CancellationToken cancellationToken);
}

/// <summary>
/// Bind Files:UploadCleanup after every signing and ingress path enforces these limits.
/// EnforcedSinceUtc is a deployment cutover, independent of the application's current TTL.
/// </summary>
public sealed class UploadCleanupOptions
{
    /// <summary>
    /// Enable historical retirement only after closing every direct grant path and confirming
    /// all service writers serialize changes through the tenant asset lock. Never infer this from age.
    /// </summary>
    public bool ExclusiveHistoricalWriters { get; set; }
    public bool CreateOnlyPendingUploads { get; set; }
    public DateTimeOffset? EnforcedSinceUtc { get; set; }
    public TimeSpan? MaximumGrantLifetime { get; set; }
    public TimeSpan? MaximumRequestDuration { get; set; }
    public TimeSpan? ClockSkewAllowance { get; set; }
}

/// <summary>Require a drained issuance window and stable storage observations in the selected tenant.</summary>
public sealed class CompletedUploadEvidence(IStorageService storage,
    IMultiTenantContextAccessor<AppTenantInfo> tenants, IOptions<UploadCleanupOptions> options,
    TimeProvider? clock = null) : IUploadCleanupEvidence
{
    public async ValueTask<bool> IsSettledAsync(PendingUploadRevision revision, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(revision);
        cancellationToken.ThrowIfCancellationRequested();
        var policy = options.Value;
        var tenant = revision.TenantId;
        var key = revision.StorageKey;
        if (!policy.CreateOnlyPendingUploads || policy.EnforcedSinceUtc is not { } cutover ||
            policy.MaximumGrantLifetime is not { } lifetime || lifetime <= TimeSpan.Zero ||
            policy.MaximumRequestDuration is not { } duration || duration <= TimeSpan.Zero ||
            policy.ClockSkewAllowance is not { } skew || skew < TimeSpan.Zero ||
            string.IsNullOrWhiteSpace(tenant) || tenant != tenants.MultiTenantContext.TenantInfo?.Id ||
            string.IsNullOrWhiteSpace(revision.OwnerType) || string.IsNullOrWhiteSpace(revision.CreatedByUserId) ||
            revision.SizeBytes <= 0 || string.IsNullOrWhiteSpace(revision.ContentType) ||
            !FileCleanupKeys.TryPending(key, tenant, revision.FileAssetId, revision.OwnerType, out _))
        {
            return false;
        }

        // Compare intervals to avoid overflowing dates supplied by configuration.
        var now = (clock ?? TimeProvider.System).GetUtcNow();
        var created = new DateTimeOffset(DateTime.SpecifyKind(revision.CreatedAtUtc, DateTimeKind.Utc));
        var deadline = revision.UploadDeadline;
        if (cutover == default || created < cutover || deadline < created || deadline - created > lifetime ||
            deadline - cutover < lifetime || deadline - cutover - lifetime < skew ||
            now - deadline <= duration || now - deadline - duration <= skew)
        {
            return false;
        }

        var first = await storage.HeadObjectAsync(key, cancellationToken).ConfigureAwait(false);
        if (first is null)
        {
            // An unused grant or a prior deletion can leave no bytes. Verify independently through GET.
            var observed = await storage.DownloadAsync(key, cancellationToken).ConfigureAwait(false);
            if (observed is not null)
            {
                await observed.Stream.DisposeAsync().ConfigureAwait(false);
                return false;
            }

            return tenant == tenants.MultiTenantContext.TenantInfo?.Id;
        }

        if (!long.TryParse(key.Split('/')[4], NumberStyles.None, CultureInfo.InvariantCulture, out var maximum) ||
            first.SizeBytes <= 0 || first.SizeBytes > maximum ||
            !revision.ContentType.Equals(first.ContentType, StringComparison.OrdinalIgnoreCase) ||
            first.LastModified < cutover || created - first.LastModified > skew ||
            (first.LastModified - deadline > duration && first.LastModified - deadline - duration > skew))
        {
            return false;
        }

        // Local metadata lacks ETags. Both providers must guarantee immutability after the cutover.
        var second = await storage.HeadObjectAsync(key, cancellationToken).ConfigureAwait(false);
        return tenant == tenants.MultiTenantContext.TenantInfo?.Id && first == second;
    }
}
