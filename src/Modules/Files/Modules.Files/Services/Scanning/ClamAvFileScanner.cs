using System.Security.Cryptography;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Domain;

namespace GhaylStack.Modules.Files.Services.Scanning;

internal sealed class ClamAvFileScanner(
    ClamAvConnectionSettings endpoint,
    IStorageService storage,
    IMultiTenantContextAccessor<AppTenantInfo> tenants) : IContentBoundFileScanner
{
    private string? TenantId => tenants.MultiTenantContext.TenantInfo?.Id;

    public ValueTask<ScanStatus> ScanAsync(string storageKey, CancellationToken cancellationToken = default) =>
        ScanCoreAsync(storageKey, null, cancellationToken);

    public ValueTask<ScanStatus> ScanAsync(
        string storageKey,
        ReadOnlyMemory<byte> expectedSha256,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return expectedSha256.Length == SHA256.HashSizeInBytes
            ? ScanCoreAsync(storageKey, expectedSha256.ToArray(), cancellationToken)
            : ValueTask.FromResult(ScanStatus.ScanFailed);
    }

    private async ValueTask<ScanStatus> ScanCoreAsync(
        string storageKey, byte[]? expected, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(endpoint.Timeout);
        try
        {
            var tenant = TenantId;
            if (string.IsNullOrWhiteSpace(tenant) || string.IsNullOrEmpty(storageKey) ||
                !ManagedUploadKeys.IsSnapshot(storageKey, tenant))
            {
                return ScanStatus.ScanFailed;
            }

            var parts = storageKey.Split('/');
            // Only an independent attempt is scannable. Equal IDs reserve the receipt namespace.
            if (parts.Length != 7 || parts[4] == parts[5] || !endpoint.TryEnter()) return ScanStatus.ScanFailed;

            var result = await InspectAsync(storageKey, tenant, expected, budget.Token).WaitAsync(budget.Token);
            budget.Token.ThrowIfCancellationRequested();
            return TenantId == tenant ? result : ScanStatus.ScanFailed;
        }
        catch (Exception)
        {
            // Storage/daemon errors can contain paths or content. Never forward exception details.
            cancellationToken.ThrowIfCancellationRequested();
            return ScanStatus.ScanFailed;
        }
    }

    private async Task<ScanStatus> InspectAsync(string key, string tenant, byte[]? expected, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var head = await storage.HeadObjectAsync(key, token);
            if (head is null || head.SizeBytes < 1 || head.SizeBytes > endpoint.MaxBytes ||
                string.IsNullOrWhiteSpace(head.ContentType))
            {
                return ScanStatus.ScanFailed;
            }

            ScanStatus status;
            byte[] digest;
            await using (var source = await OpenAsync(key, tenant, head, token))
            {
                (status, digest) = await ClamAvProtocol.ScanAsync(endpoint, source, head.SizeBytes, token);
            }

            if (status is not (ScanStatus.Clean or ScanStatus.Infected)) return ScanStatus.ScanFailed;

            if (expected is not null && !CryptographicOperations.FixedTimeEquals(digest, expected))
            {
                return ScanStatus.ScanFailed;
            }

            RequireContext(tenant, token);
            var current = await storage.HeadObjectAsync(key, token);
            return current == head ? status : ScanStatus.ScanFailed;
        }
        finally
        {
            // A non-cooperative storage call retains its slot until actual completion.
            endpoint.Exit();
        }
    }

    private async Task<Stream> OpenAsync(string key, string tenant, StoredObjectMetadata head, CancellationToken token)
    {
        RequireContext(tenant, token);
        var response = await storage.DownloadAsync(key, token);
        if (response?.Stream is null) throw new InvalidDataException();
        try
        {
            RequireContext(tenant, token);
            if ((response.ContentLength is long length && length != head.SizeBytes) ||
                !string.Equals(response.ContentType, head.ContentType, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException();
            }

            return response.Stream;
        }
        catch
        {
            await response.Stream.DisposeAsync();
            throw;
        }
    }

    private void RequireContext(string expected, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (TenantId != expected) throw new InvalidOperationException("Scanner tenant changed.");
    }
}
