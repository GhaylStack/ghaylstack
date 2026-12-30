using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Files.Jobs;

public sealed partial class MigrateLegacyPublicFileKeysJob(
    IServiceScopeFactory scopeFactory,
    IOptions<FilesOptions> options,
    ILogger<MigrateLegacyPublicFileKeysJob> logger)
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenants = await ReadTenantsAsync(cancellationToken).ConfigureAwait(false);
        var batchSize = Math.Max(1, options.Value.LegacyKeyMigrationBatchSize);
        var failed = false;
        foreach (var tenant in tenants)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                failed |= await ProcessTenantAsync(tenant, batchSize, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested)
            {
                TenantFailed(logger, tenant.Id, error.GetType().Name);
                failed = true;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (failed)
        {
            throw new InvalidOperationException("One or more public file relocations failed.");
        }
    }

    private async Task<IReadOnlyList<AppTenantInfo>> ReadTenantsAsync(CancellationToken cancellationToken)
    {
        var catalog = scopeFactory.CreateAsyncScope();
        await using var lease = catalog.ConfigureAwait(false);
        var store = catalog.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        var tenants = await store.GetAllAsync().ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return TenantEnumeration.MaterializeTenants(tenants);
    }

    private async Task<bool> ProcessTenantAsync(AppTenantInfo tenant, int size, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenant.Id);
        var binding = scopeFactory.CreateAsyncScope();
        await using var lease = binding.ConfigureAwait(false);
        var services = binding.ServiceProvider;
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        var prior = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>().MultiTenantContext;
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            var failed = false;
            Guid? after = null;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var page = await ReadPageAsync(tenant.Id, after, size, cancellationToken).ConfigureAwait(false);
                if (page.Count == 0)
                {
                    return failed;
                }

                foreach (var file in page)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        await RelocateAsync(tenant.Id, file, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception error) when (!cancellationToken.IsCancellationRequested)
                    {
                        FileFailed(logger, file.Id, error.GetType().Name);
                        failed = true;
                    }
                }

                // Keep advancing even if a failing object remains eligible for the next run.
                after = page[^1].Id;
            }
        }
        finally
        {
            setter.MultiTenantContext = prior;
        }
    }

    private async Task<List<FileAsset>> ReadPageAsync(string tenantId, Guid? after, int size, CancellationToken cancellationToken)
    {
        var page = scopeFactory.CreateAsyncScope();
        await using var lease = page.ConfigureAwait(false);
        var db = BoundDatabase(page.ServiceProvider, tenantId);
        var files = db.FileAssets.AsNoTracking().IgnoreQueryFilters([QueryFilters.SoftDelete])
            .Where(file => EF.Property<string>(file, "TenantId") == tenantId
                && file.Status == FileAssetStatus.Available && file.Visibility == Visibility.Public
                && !EF.Functions.Like(file.StorageKey, StorageVisibilityRoot.Public + "%")
                && !EF.Functions.Like(file.StorageKey, StorageVisibilityRoot.Private + "%"));
        if (after is { } cursor)
        {
            files = files.Where(file => file.Id.CompareTo(cursor) > 0);
        }

        return await files.OrderBy(file => file.Id).Take(size).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task RelocateAsync(string tenantId, FileAsset snapshot, CancellationToken cancellationToken)
    {
        // Isolate every write so a failed relocation cannot be flushed by the next item.
        var write = scopeFactory.CreateAsyncScope();
        await using var lease = write.ConfigureAwait(false);
        var services = write.ServiceProvider;
        BoundDatabase(services, tenantId);
        var policies = services.GetRequiredService<FileAccessPolicyRegistry>();
        if (snapshot.ScanStatus is not (ScanStatus.Clean or ScanStatus.NotScanned)
            || policies.ForGenericListing(snapshot.OwnerType) is null
            || !FileListing.MatchesPublicKey(snapshot, tenantId, rooted: false)
            || services.GetService<IFileScanner>() is not IContentBoundFileScanner
            || services.GetService<IUploadSnapshotStore>() is null
            || services.GetService<IUploadRetirementStore>() is null)
        {
            throw new InvalidOperationException("Public relocation prerequisites were not met.");
        }

        // The relocator owns verification, publication and evidence-based retirement.
        var relocator = services.GetRequiredService<FileStorageRelocator>();
        await relocator.ApplyAsync(snapshot.Id, current => StillEligible(snapshot, current, tenantId),
            cancellationToken).ConfigureAwait(false);
    }

    private static bool StillEligible(FileAsset snapshot, FileAsset current, string tenantId)
        => current.Id == snapshot.Id && current.OwnerId == snapshot.OwnerId
            && current.Visibility == Visibility.Public && current.Status == FileAssetStatus.Available
            && current.SizeBytes == snapshot.SizeBytes && current.ScanStatus == snapshot.ScanStatus
            && current.IsDeleted == snapshot.IsDeleted && current.UpdatedAtUtc == snapshot.UpdatedAtUtc
            && string.Equals(current.OwnerType, snapshot.OwnerType, StringComparison.Ordinal)
            && string.Equals(current.CreatedByUserId, snapshot.CreatedByUserId, StringComparison.Ordinal)
            && string.Equals(current.StorageKey, snapshot.StorageKey, StringComparison.Ordinal)
            && FileListing.MatchesPublicKey(current, tenantId, rooted: false);

    private static FilesDbContext BoundDatabase(IServiceProvider services, string tenantId)
    {
        var db = services.GetRequiredService<FilesDbContext>();
        return string.Equals(db.TenantInfo?.Id, tenantId, StringComparison.Ordinal)
            ? db
            : throw new InvalidOperationException("The file database is outside the requested tenant scope.");
    }

    [LoggerMessage(1, LogLevel.Error, "File relocation failed for asset {AssetId} ({Failure}).")]
    private static partial void FileFailed(ILogger logger, Guid assetId, string failure);

    [LoggerMessage(2, LogLevel.Error, "File relocation failed for tenant {TenantId} ({Failure}).")]
    private static partial void TenantFailed(ILogger logger, string tenantId, string failure);
}
