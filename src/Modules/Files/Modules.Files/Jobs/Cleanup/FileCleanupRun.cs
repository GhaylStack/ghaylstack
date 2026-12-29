using System.Diagnostics.CodeAnalysis;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Files.Jobs.Cleanup;

internal enum CleanupResult { Skipped, Removed, Deferred, Recovered }

/// <summary>One immutable UTC cutoff per invocation. Each tenant gets fresh database and provider scopes.</summary>
internal sealed class FileCleanupRun
{
    private static readonly Action<ILogger, int, int, int, int, Exception?> Summary =
        LoggerMessage.Define<int, int, int, int>(LogLevel.Information, new EventId(1860, "FileCleanup"),
            "File cleanup removed {Removed} rows and recovered {Recovered} staging sets. " +
            "{Deferred} pending decisions and {Failed} failures remain.");
    private static readonly Action<ILogger, int, int, int, Exception?> Reconcile =
        LoggerMessage.Define<int, int, int>(LogLevel.Warning, new EventId(1861, "ReconcileFiles"),
            "Reconciliation includes pending uploads ({PendingCount}) and published files ({PublishedCount}). " +
            "Cleanup failures awaiting retry ({RetryCount}).");
    private static readonly Action<ILogger, Exception?> TenantFailed =
        LoggerMessage.Define(LogLevel.Error, new EventId(1862, "TenantCleanupFailed"),
            "A tenant cleanup could not finish. Remaining work requires a retry.");

    private readonly DateTimeOffset _now = DateTimeOffset.UtcNow;
    private int _removed;
    private int _recovered;
    private int _pendingDeferred;
    private int _publishedDeferred;
    private int _failed;

    [SuppressMessage("Design", "CA1031", Justification = "Continue other tenants and report aggregate failure to Hangfire.")]
    internal static async Task RunAsync(IServiceScopeFactory scopes, ILogger logger, int? deletedRetentionDays,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var run = new FileCleanupRun();
        var tenants = await TenantsAsync(scopes).ConfigureAwait(false);
        foreach (var tenant in tenants)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                await run.InTenantAsync(scopes, tenant, deletedRetentionDays, token).ConfigureAwait(false);
            }
            catch (Exception) when (!token.IsCancellationRequested)
            {
                run._failed++;
                TenantFailed(logger, null);
            }
        }

        token.ThrowIfCancellationRequested();
        var deferred = run._pendingDeferred + run._publishedDeferred;
        Summary(logger, run._removed, run._recovered, deferred, run._failed, null);
        if (deferred != 0 || run._failed != 0)
        {
            Reconcile(logger, run._pendingDeferred, run._publishedDeferred, run._failed, null);
        }

        if (run._failed != 0)
        {
            throw new InvalidOperationException("One or more file cleanups require a retry.");
        }
    }

    private static async Task<IReadOnlyList<AppTenantInfo>> TenantsAsync(IServiceScopeFactory scopes)
    {
        var scope = scopes.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var store = scope.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        return (await store.GetAllAsync().ConfigureAwait(false)).MaterializeTenants();
    }

    private async Task InTenantAsync(IServiceScopeFactory scopes, AppTenantInfo tenant,
        int? deletedRetentionDays, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenant.Id);
        var scope = scopes.CreateAsyncScope();
        await using var lifetime = scope.ConfigureAwait(false);
        var services = scope.ServiceProvider;
        var accessor = services.GetRequiredService<IMultiTenantContextAccessor<AppTenantInfo>>();
        var setter = services.GetRequiredService<IMultiTenantContextSetter>();
        var prior = accessor.MultiTenantContext;
        try
        {
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(tenant);
            var days = deletedRetentionDays ?? services.GetRequiredService<IOptions<FilesOptions>>().Value.SoftDeleteRetentionDays;
            ArgumentOutOfRangeException.ThrowIfNegative(days);
            var db = services.GetRequiredService<FilesDbContext>();
            var worker = new FileCleanupWorker(db, tenant.Id, accessor,
                services.GetRequiredService<IStorageService>(), services.GetService<IUploadSnapshotStore>(),
                services.GetService<IUploadCleanupEvidence>(), _now, _now.AddDays(-days));
            worker.RequireTenant();
            await ProcessAsync(worker, db, tenant.Id, deletedRetentionDays.HasValue, token).ConfigureAwait(false);
        }
        finally
        {
            setter.MultiTenantContext = prior;
        }
    }

    [SuppressMessage("Design", "CA1031", Justification = "Keep failed rows for retry and make progress on the rest of the page.")]
    private async Task ProcessAsync(FileCleanupWorker worker, FilesDbContext db, string tenant,
        bool deleted, CancellationToken token)
    {
        const int pageSize = 100;
        var rows = db.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete]).AsNoTracking()
            .Where(row => EF.Property<string>(row, "TenantId") == tenant);
        if (deleted)
        {
            rows = rows.Where(row => row.IsDeleted && row.DeletedOnUtc != null);
            if (db.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
            {
                rows = rows.Where(row => row.DeletedOnUtc < worker.DeleteBefore);
            }
        }
        else
        {
            // Final rows retain deterministic receipts for late PUTs and interrupted retirement.
            rows = rows.Where(row => row.Status != FileAssetStatus.PendingUpload || row.UploadDeadline != null);
            if (db.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
            {
                rows = rows.Where(row => row.Status != FileAssetStatus.PendingUpload || row.UploadDeadline < _now);
            }
        }

        Guid? cursor = null;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            worker.RequireTenant();
            var page = cursor is { } previous ? rows.Where(row => row.Id.CompareTo(previous) > 0) : rows;
            var selected = await page.OrderBy(row => row.Id).Take(pageSize).ToListAsync(token).ConfigureAwait(false);
            foreach (var selection in selected)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var result = await worker.ProcessAsync(selection, deleted, token).ConfigureAwait(false);
                    switch (result)
                    {
                        case CleanupResult.Removed: _removed++; break;
                        case CleanupResult.Recovered: _recovered++; break;
                        case CleanupResult.Deferred when selection.Status == FileAssetStatus.PendingUpload:
                            _pendingDeferred++;
                            break;
                        case CleanupResult.Deferred: _publishedDeferred++; break;
                    }
                }
                catch (Exception) when (!token.IsCancellationRequested)
                {
                    _failed++;
                }
            }

            if (selected.Count < pageSize)
            {
                return;
            }

            cursor = selected[^1].Id;
        }
    }
}
