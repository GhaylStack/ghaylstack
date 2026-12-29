using System.Net;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage.DTOs;
using GhaylStack.Framework.Storage.S3;
using GhaylStack.Framework.Storage.Services;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Framework.Storage;

public sealed class QuotaMeteredStorageService : IStorageService
{
    private const QuotaResource Resource = QuotaResource.StorageBytes;

    // Scopes within a process must not both observe and refund the same pre-delete size.
    private static readonly SemaphoreSlim[] Mutations = Enumerable.Range(0, 64)
        .Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    private static readonly Action<ILogger, Exception?> RefundFailed =
        LoggerMessage.Define(LogLevel.Error, new EventId(1811, nameof(RefundFailed)),
            "An upload reservation requires quota reconciliation.");

    private readonly IStorageService _inner;
    private readonly IQuotaService _quotas;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenantAccessor;
    private readonly ILogger<QuotaMeteredStorageService> _logger;

    public QuotaMeteredStorageService(IStorageService inner, IQuotaService quotas,
        IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor, ILogger<QuotaMeteredStorageService> logger)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _quotas = quotas ?? throw new ArgumentNullException(nameof(quotas));
        _tenantAccessor = tenantAccessor ?? throw new ArgumentNullException(nameof(tenantAccessor));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    // The host can authorize infrastructure work with no selected tenant.
    private string? CurrentTenant => StoragePath.TenantId(_tenantAccessor);

    private string? CheckTenant(string? path)
    {
        var tenant = CurrentTenant;
        if (tenant is not null && StoragePath.TryParse(path?.Replace('\\', '/'), out var key, out _))
        {
            StoragePath.RequireTenant(key, tenant);
        }

        return tenant;
    }

    private static SemaphoreSlim MutationFor(string tenant) =>
        Mutations[StringComparer.Ordinal.GetHashCode(tenant) & (Mutations.Length - 1)];

    public async Task<string> UploadAsync<T>(FileUploadRequest request, FileType fileType,
        CancellationToken cancellationToken = default) where T : class
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (CurrentTenant is not { } tenant)
        {
            return await _inner.UploadAsync<T>(request, fileType, cancellationToken).ConfigureAwait(false);
        }

        // Freeze the request across the asynchronous capacity check.
        if (request.Data is null || request.Data.Count > FileTypeMetadata.GetRules(fileType).MaxSizeInMB * 1024 * 1024)
        {
            throw new InvalidOperationException("The file is missing or exceeds the size limit.");
        }

        var snapshot = new FileUploadRequest
        {
            FileName = request.FileName,
            ContentType = request.ContentType,
            Data = [.. request.Data]
        };
        var amount = snapshot.Data.Count;
        var reservation = await _quotas.CheckAndRecordAsync(tenant, Resource, amount, cancellationToken)
            .ConfigureAwait(false);
        if (!reservation.Allowed)
        {
            throw new CustomException("Storage quota exceeded.", errors: null, HttpStatusCode.InsufficientStorage)
                .Localized("Storage.QuotaExceeded", reservation.CurrentUsage, reservation.Limit);
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await _inner.UploadAsync<T>(snapshot, fileType, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await ReleaseReservationAsync(tenant, amount).ConfigureAwait(false);
            throw;
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1031",
        Justification = "Preserve the upload failure even if the separate quota store also fails.")]
    private async Task ReleaseReservationAsync(string tenant, int amount)
    {
        try
        {
            await _quotas.RecordAsync(tenant, Resource, -amount, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            RefundFailed(_logger, null);
        }
    }

    public async Task RemoveAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (CheckTenant(path) is not { } tenant)
        {
            await _inner.RemoveAsync(path, cancellationToken).ConfigureAwait(false);
            return;
        }

        var gate = MutationFor(tenant);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var bytes = await _inner.GetSizeAsync(path, cancellationToken).ConfigureAwait(false);
            if (_inner is S3StorageService remote)
            {
                if (!await remote.TryRemoveAsync(path, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }
            }
            else
            {
                await _inner.RemoveAsync(path, cancellationToken).ConfigureAwait(false);
            }

            if (bytes > 0 && !await _inner.ExistsAsync(path, CancellationToken.None).ConfigureAwait(false))
            {
                await _quotas.RecordAsync(tenant, Resource, -bytes, CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task CopyAsync(string sourceKey, string destinationKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = CheckTenant(sourceKey);
        CheckTenant(destinationKey);
        if (tenant is null)
        {
            await _inner.CopyAsync(sourceKey, destinationKey, cancellationToken).ConfigureAwait(false);
            return;
        }

        var gate = MutationFor(tenant);
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _inner.CopyAsync(sourceKey, destinationKey, cancellationToken).ConfigureAwait(false);
            var bytes = await _inner.GetSizeAsync(destinationKey, CancellationToken.None).ConfigureAwait(false);
            if (bytes > 0)
            {
                await _quotas.RecordAsync(tenant, Resource, bytes, CancellationToken.None).ConfigureAwait(false);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public Task<FileDownloadResponse?> DownloadAsync(string path, CancellationToken cancellationToken = default)
    {
        CheckTenant(path);
        return _inner.DownloadAsync(path, cancellationToken);
    }

    public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default)
    {
        CheckTenant(path);
        return _inner.ExistsAsync(path, cancellationToken);
    }

    public Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default)
    {
        CheckTenant(path);
        return _inner.GetSizeAsync(path, cancellationToken);
    }

    public Task<StoredObjectMetadata?> HeadObjectAsync(string storageKey, CancellationToken cancellationToken = default)
    {
        CheckTenant(storageKey);
        return _inner.HeadObjectAsync(storageKey, cancellationToken);
    }

    public Task<PresignedUploadUrl> GenerateUploadUrlAsync(string storageKey, string contentType, long maxBytes,
        TimeSpan ttl, CancellationToken cancellationToken = default)
    {
        CheckTenant(storageKey);
        return _inner.GenerateUploadUrlAsync(storageKey, contentType, maxBytes, ttl, cancellationToken);
    }

    public Task<Uri> GenerateDownloadUrlAsync(string storageKey, TimeSpan ttl, string? responseContentDisposition = null,
        CancellationToken cancellationToken = default)
    {
        CheckTenant(storageKey);
        return _inner.GenerateDownloadUrlAsync(storageKey, ttl, responseContentDisposition, cancellationToken);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1055",
        Justification = "The storage contract returns a durable string reference.")]
    public string BuildPublicUrl(string storageKey)
    {
        CheckTenant(storageKey);
        return _inner.BuildPublicUrl(storageKey);
    }
}
