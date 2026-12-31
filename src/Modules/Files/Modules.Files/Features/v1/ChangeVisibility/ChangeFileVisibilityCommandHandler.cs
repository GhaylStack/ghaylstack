using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Features.v1.Internal;
using GhaylStack.Modules.Files.Localization;
using GhaylStack.Modules.Files.Services;
using GhaylStack.Modules.Files.Services.Delivery;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Files.Features.v1.ChangeVisibility;

public sealed class ChangeFileVisibilityCommandHandler(
    FilesDbContext db,
    FileAccessPolicyRegistry policies,
    ICurrentUser currentUser,
    IStorageService storage,
    FileStorageRelocator relocator)
    : ICommandHandler<ChangeFileVisibilityCommand, FileAssetDto>
{
    public async ValueTask<FileAssetDto> Handle(ChangeFileVisibilityCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        cancellationToken.ThrowIfCancellationRequested();
        var next = cmd.Visibility;
        if (next is not (Visibility.Public or Visibility.Private))
        {
            throw new CustomException($"Unknown visibility value '{next}'.", [], HttpStatusCode.BadRequest)
                .Localized<FilesResources>("Files.UnknownVisibility", next);
        }

        var request = FileRequest.Capture(db, currentUser);
        var snapshot = await db.FileAssets.AsNoTracking()
            .SingleOrDefaultAsync(file => file.Id == cmd.FileAssetId
                && EF.Property<string>(file, "TenantId") == request.Tenant
                && !file.IsDeleted && file.DeletedOnUtc == null, cancellationToken)
            ?? throw FileRequest.Missing();

        request.Recheck(db, currentUser);
        var policy = FileRequest.Resolve(policies, snapshot);
        if (policy is null || !string.Equals(policy.OwnerType, snapshot.OwnerType, StringComparison.OrdinalIgnoreCase))
        {
            throw new ForbiddenException("no policy").Localized<FilesResources>("Files.NoAccessPolicy");
        }

        if (!await policy.CanChangeVisibilityAsync(FileRequest.Context(snapshot), request.Actor, cancellationToken))
        {
            throw Denied();
        }

        request.Recheck(db, currentUser);
        var revision = FileGrant.Version(snapshot);
        if (snapshot.Status == FileAssetStatus.Available)
        {
            await CheckPlacementAsync(snapshot, request.Tenant, policy, next, cancellationToken);
        }

        FileRequest.RequireCleanContext(db);
        request.Recheck(db, currentUser);

        // The relocator can retry this callback with a newly locked row.
        bool ApplyDecision(FileAsset current)
        {
            cancellationToken.ThrowIfCancellationRequested();
            request.Recheck(db, currentUser);
            if (current.IsDeleted || current.DeletedOnUtc is not null
                || !string.Equals(db.Entry(current).Property<string>("TenantId").CurrentValue,
                    request.Tenant, StringComparison.Ordinal))
            {
                throw FileRequest.Missing();
            }

            if (current.Status != snapshot.Status || current.ScanStatus != snapshot.ScanStatus
                || !string.Equals(FileGrant.Version(current), revision, StringComparison.Ordinal)
                || !ReferenceEquals(policy, FileRequest.Resolve(policies, current))
                || (current.Status == FileAssetStatus.Available && next == Visibility.Public && policy.RequiresPrivateFiles))
            {
                throw Denied();
            }

            current.ChangeVisibility(next);
            // A historical storage key can still require migration when visibility is unchanged.
            return true;
        }

        void GuardSave(object? sender, SavingChangesEventArgs args)
        {
            cancellationToken.ThrowIfCancellationRequested();
            request.Recheck(db, currentUser);
            if (!ReferenceEquals(policy, FileRequest.Resolve(policies, snapshot))
                || (next == Visibility.Public && policy.RequiresPrivateFiles))
            {
                throw Denied();
            }
        }

        FileAsset committed;
        db.SavingChanges += GuardSave;
        try
        {
            committed = await relocator.ApplyAsync(snapshot.Id, ApplyDecision, cancellationToken)
                ?? throw FileRequest.Missing();
        }
        finally
        {
            db.SavingChanges -= GuardSave;
        }

        request.Recheck(db, currentUser);
        return FileAssetMapper.Project(committed, request.Tenant, storage);
    }

    private async Task CheckPlacementAsync(
        FileAsset file,
        string tenant,
        IFileAccessPolicy policy,
        Visibility next,
        CancellationToken cancellationToken)
    {
        if (ManagedFilePath.ForGrant(file.StorageKey) is not { } path
            || !string.Equals(path.TenantId, tenant, StringComparison.Ordinal)
            || path.FileId != file.Id
            || !string.Equals(path.FileName, file.FileName, StringComparison.Ordinal)
            || !string.Equals(path.OwnerType, file.OwnerType, StringComparison.OrdinalIgnoreCase))
        {
            throw Denied();
        }

        if (next == Visibility.Public
            && (policy.RequiresPrivateFiles || !MayPublish(path.OwnerType)
                || file.ScanStatus != ScanStatus.Clean || file.SizeBytes is not > 0
                || !ManagedFileReader.AllowedType(file.FileName, file.ContentType)))
        {
            throw Denied();
        }

        var destination = StorageKeyBuilder.ForVisibility(file.StorageKey, next);
        if (destination.Length > 512 || await db.FileAssets
            .IgnoreQueryFilters([QueryFilters.SoftDelete])
            .AnyAsync(other => other.Id != file.Id
                && EF.Property<string>(other, "TenantId") == tenant
                && (other.StorageKey == file.StorageKey || other.StorageKey == destination), cancellationToken))
        {
            throw Denied();
        }
    }

    private static bool MayPublish(string ownerType) =>
        string.Equals(ownerType, "User", StringComparison.OrdinalIgnoreCase)
        || string.Equals(ownerType, "MyFiles", StringComparison.OrdinalIgnoreCase)
        || string.Equals(ownerType, "Product", StringComparison.OrdinalIgnoreCase);

    private static CustomException Denied() =>
        new ForbiddenException("not allowed to change this file's visibility")
            .Localized<FilesResources>("Files.NotAllowedToChangeVisibility");
}
