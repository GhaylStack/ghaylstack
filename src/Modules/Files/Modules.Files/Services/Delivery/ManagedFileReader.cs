using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.DTOs;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Files.Services.Delivery;

internal sealed class ManagedFileReader(
    FilesDbContext db,
    IStorageService storage,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
    TimeProvider clock,
    FileAccessPolicyRegistry? policies = null)
{
    internal Task<FileDownloadResponse?> OpenAsync(ManagedFilePath path, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(token => AdmitAsync(path, token), cancellationToken);

    private async Task<FileDownloadResponse?> AdmitAsync(ManagedFilePath path, CancellationToken cancellationToken)
    {
        if (!TenantMatches(path.TenantId))
        {
            return null;
        }

        FileDownloadResponse? pending = null;
        try
        {
            var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var asset = await CurrentRow(path).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
                if (!Eligible(asset, path) || !TenantMatches(path.TenantId))
                {
                    return null;
                }

                // The stream is opened while the read lock still excludes relocation, deletion and rescanning.
                pending = await storage.DownloadAsync(path.Key, cancellationToken).ConfigureAwait(false);
                if (pending is null || !pending.Stream.CanRead || pending.FileName != path.FileName ||
                    pending.ContentLength != asset!.SizeBytes || (pending.Stream.CanSeek && pending.Stream.Length != asset.SizeBytes) ||
                    !AllowedType(path.FileName, pending.ContentType) ||
                    !TenantMatches(path.TenantId))
                {
                    return null;
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            // Transfer ownership only after transaction disposal. A retry must discard the old stream.
            var admitted = pending;
            pending = null;
            return admitted;
        }
        finally
        {
            if (pending is not null)
            {
                await pending.Stream.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private IQueryable<FileAsset> CurrentRow(ManagedFilePath path)
    {
        // Do not use a read replica. PostgreSQL rejects this locking statement on a read-only node.
        IQueryable<FileAsset> rows = db.Database.ProviderName switch
        {
            "Npgsql.EntityFrameworkCore.PostgreSQL" => db.FileAssets.FromSql($"""
                SELECT * FROM "files"."FileAssets"
                WHERE "Id" = {path.FileId} AND "TenantId" = {path.TenantId}
                FOR SHARE
                """),
            "Microsoft.EntityFrameworkCore.Sqlite" => db.FileAssets.Where(file => file.Id == path.FileId),
            _ => throw new NotSupportedException("This database cannot provide a verified file admission lock.")
        };
        return rows.AsNoTracking();
    }

    private bool TenantMatches(string tenantId) =>
        db.TenantInfo?.Id == tenantId &&
        tenantAccessor.MultiTenantContext.TenantInfo is { IsActive: true } selected &&
        selected.Id == tenantId && selected.ValidUpto >= clock.GetUtcNow().UtcDateTime;

    private bool Eligible(FileAsset? asset, ManagedFilePath path)
    {
        if (asset is not { Status: FileAssetStatus.Available, Visibility: Visibility.Public, ScanStatus: ScanStatus.Clean,
            IsDeleted: false, DeletedOnUtc: null, SizeBytes: >= 0 } ||
            asset.Id != path.FileId || asset.StorageKey != path.Key || asset.FileName != path.FileName ||
            !path.OwnerType.Equals(asset.OwnerType, StringComparison.OrdinalIgnoreCase) ||
            !AllowedType(path.FileName, asset.ContentType))
        {
            return false;
        }

        // The authenticated CanReadAsync contract cannot establish an anonymous grant.
        // A reviewed owner in the path allowlist also needs a real non-private policy.
        var policy = policies?.Resolve(asset.OwnerType);
        return policy is { RequiresPrivateFiles: false } &&
            path.OwnerType.Equals(policy.OwnerType, StringComparison.OrdinalIgnoreCase);
    }

    internal static bool AllowedType(string name, string? contentType)
    {
        if (string.IsNullOrEmpty(contentType) || !contentType.All(char.IsAscii))
        {
            return false;
        }

        var type = contentType.ToUpperInvariant();
        return Path.GetExtension(name).ToUpperInvariant() switch
        {
            ".JPEG" or ".JPG" => type == "IMAGE/JPEG",
            ".PNG" => type == "IMAGE/PNG",
            ".WEBP" => type == "IMAGE/WEBP",
            ".GIF" => type == "IMAGE/GIF",
            ".ICO" => type is "IMAGE/X-ICON" or "IMAGE/VND.MICROSOFT.ICON",
            ".PDF" => type == "APPLICATION/PDF",
            ".DOCX" => type == "APPLICATION/VND.OPENXMLFORMATS-OFFICEDOCUMENT.WORDPROCESSINGML.DOCUMENT",
            ".XLSX" => type == "APPLICATION/VND.OPENXMLFORMATS-OFFICEDOCUMENT.SPREADSHEETML.SHEET",
            ".PPTX" => type == "APPLICATION/VND.OPENXMLFORMATS-OFFICEDOCUMENT.PRESENTATIONML.PRESENTATION",
            ".TXT" => type == "TEXT/PLAIN",
            ".CSV" => type == "TEXT/CSV",
            ".ZIP" => type is "APPLICATION/ZIP" or "APPLICATION/X-ZIP-COMPRESSED",
            _ => false
        };
    }
}
