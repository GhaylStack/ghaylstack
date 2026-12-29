using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.DTOs;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Files.Services.Delivery;

internal sealed record ManagedFileDownload(FileDownloadResponse Response, string? OriginalName, bool Inline);

internal sealed class ManagedFileReader(
    FilesDbContext db,
    IStorageService storage,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
    TimeProvider clock,
    TenantAccessWindow access,
    FileAccessPolicyRegistry? policies = null)
{
    internal Task<ManagedFileDownload?> OpenAsync(ManagedFilePath path, FileGrant? grant, CancellationToken cancellationToken) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(token => AdmitAsync(path, grant, token), cancellationToken);

    private async Task<ManagedFileDownload?> AdmitAsync(ManagedFilePath path, FileGrant? grant,
        CancellationToken cancellationToken)
    {
        if (!TenantMatches(path.TenantId, grant))
        {
            return null;
        }

        FileDownloadResponse? pending = null;
        string? originalName = null;
        try
        {
            var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var asset = await CurrentRow(db, path.FileId, path.TenantId)
                    .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
                if (asset is null || !await AllowedAsync(asset, path, grant, cancellationToken).ConfigureAwait(false) ||
                    !TenantMatches(path.TenantId, grant))
                {
                    return null;
                }

                // The stream is opened while the read lock still excludes relocation, deletion and rescanning.
                pending = await storage.DownloadAsync(path.Key, cancellationToken).ConfigureAwait(false);
                if (pending is null || !pending.Stream.CanRead || pending.FileName != path.FileName ||
                    pending.ContentLength != asset.SizeBytes || (pending.Stream.CanSeek && pending.Stream.Length != asset.SizeBytes) ||
                    !AllowedType(path.FileName, pending.ContentType) ||
                    !TenantMatches(path.TenantId, grant))
                {
                    return null;
                }

                originalName = grant is null ? null : asset.OriginalFileName;
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            // Transfer ownership only after transaction disposal. A retry must discard the old stream.
            var admitted = new ManagedFileDownload(pending, originalName, grant?.Inline ?? true);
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

    internal static IQueryable<FileAsset> CurrentRow(FilesDbContext db, Guid fileId, string tenantId)
    {
        // Do not use a read replica. PostgreSQL rejects this locking statement on a read-only node.
        IQueryable<FileAsset> rows = db.Database.ProviderName switch
        {
            "Npgsql.EntityFrameworkCore.PostgreSQL" => db.FileAssets.FromSql($"""
                SELECT * FROM "files"."FileAssets"
                WHERE "Id" = {fileId} AND "TenantId" = {tenantId}
                FOR SHARE
                """),
            "Microsoft.EntityFrameworkCore.Sqlite" => db.FileAssets.Where(file => file.Id == fileId),
            _ => throw new NotSupportedException("This database cannot provide a verified file admission lock.")
        };
        return rows.AsNoTracking();
    }

    private bool TenantMatches(string tenantId, FileGrant? grant) =>
        (grant is null || (grant.Subject.TenantId == tenantId && grant.Subject.ExpiresAt > clock.GetUtcNow())) &&
        db.TenantInfo?.Id == tenantId &&
        tenantAccessor.MultiTenantContext.TenantInfo is { IsActive: true } selected &&
        selected.Id == tenantId && access.Allows(selected, clock.GetUtcNow().UtcDateTime);

    private Task<bool> AllowedAsync(FileAsset asset, ManagedFilePath path, FileGrant? grant, CancellationToken token)
    {
        if (grant is not null)
        {
            return grant.Key == path.Key && grant.Revision == FileGrant.Version(asset)
                ? CanReadAsync(asset, path, policies, grant.Subject.SubjectId, token)
                : Task.FromResult(false);
        }

        // Only the three reviewed public owners are admitted by the anonymous path parser.
        return Task.FromResult(asset.Visibility == Visibility.Public &&
            PolicyFor(asset, path, policies) is { RequiresPrivateFiles: false });
    }

    internal static Task<bool> CanReadAsync(FileAsset asset, ManagedFilePath path, FileAccessPolicyRegistry? policies,
        string userId, CancellationToken token)
    {
        var policy = PolicyFor(asset, path, policies);
        if (policy is null || (policy.RequiresPrivateFiles && asset.Visibility != Visibility.Private))
        {
            return Task.FromResult(false);
        }

        var context = new FileAccessContext(asset.Id, asset.OwnerType, asset.OwnerId, asset.CreatedByUserId,
            (int)asset.Visibility);
        return policy.CanReadAsync(context, userId, token);
    }

    private static IFileAccessPolicy? PolicyFor(FileAsset asset, ManagedFilePath path, FileAccessPolicyRegistry? policies)
    {
        if (asset is not { Status: FileAssetStatus.Available, Visibility: Visibility.Public or Visibility.Private,
            ScanStatus: ScanStatus.Clean, IsDeleted: false, DeletedOnUtc: null, SizeBytes: >= 0 } ||
            asset.Id != path.FileId || asset.StorageKey != path.Key || asset.FileName != path.FileName ||
            !path.OwnerType.Equals(asset.OwnerType, StringComparison.OrdinalIgnoreCase) ||
            !AllowedType(path.FileName, asset.ContentType))
        {
            return null;
        }

        var policy = policies?.Resolve(asset.OwnerType);
        return path.OwnerType.Equals(policy?.OwnerType, StringComparison.OrdinalIgnoreCase) ? policy : null;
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
