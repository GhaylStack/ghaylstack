using System.Net;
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
    FileStorageRelocator relocator) : ICommandHandler<ChangeFileVisibilityCommand, FileAssetDto>
{
    public async ValueTask<FileAssetDto> Handle(ChangeFileVisibilityCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        cancellationToken.ThrowIfCancellationRequested();
        if (cmd.Visibility is not (Visibility.Public or Visibility.Private))
        {
            throw new CustomException($"Unknown visibility value '{cmd.Visibility}'.", errors: null, HttpStatusCode.BadRequest)
                .Localized<FilesResources>("Files.UnknownVisibility", cmd.Visibility);
        }

        var caller = FileRequest.Capture(db, currentUser);
        var before = await db.FileAssets.AsNoTracking().SingleOrDefaultAsync(
            asset => asset.Id == cmd.FileAssetId && EF.Property<string>(asset, "TenantId") == caller.Tenant &&
                !asset.IsDeleted && asset.DeletedOnUtc == null, cancellationToken).ConfigureAwait(false)
            ?? throw FileRequest.Missing();
        caller.Recheck(db, currentUser);
        var policy = FileRequest.Resolve(policies, before) ??
            throw new ForbiddenException("no policy").Localized<FilesResources>("Files.NoAccessPolicy");
        if (!await policy.CanChangeVisibilityAsync(FileRequest.Context(before), caller.Actor, cancellationToken)
                .ConfigureAwait(false))
        {
            throw Denied();
        }

        caller.Recheck(db, currentUser);
        if (before.Status == FileAssetStatus.Available)
        {
            await CheckPlacementAsync(before, cmd.Visibility, caller.Tenant, policy, cancellationToken)
                .ConfigureAwait(false);
        }

        return await ApplyAsync(before, cmd.Visibility, caller, policy, cancellationToken).ConfigureAwait(false);
    }

    private async Task CheckPlacementAsync(FileAsset before, Visibility next, string tenant,
        IFileAccessPolicy policy, CancellationToken token)
    {
        if (ManagedFilePath.ForGrant(before.StorageKey) is not { } path || path.TenantId != tenant ||
            path.FileId != before.Id || path.FileName != before.FileName ||
            !path.OwnerType.Equals(before.OwnerType, StringComparison.OrdinalIgnoreCase))
        {
            throw Denied();
        }

        if (next == Visibility.Public && (policy.RequiresPrivateFiles ||
            path.OwnerType is not ("User" or "MyFiles" or "Product") ||
            before.ScanStatus != ScanStatus.Clean || before.SizeBytes <= 0 ||
            !ManagedFileReader.AllowedType(path.FileName, before.ContentType)))
        {
            throw Denied();
        }

        var destination = StorageKeyBuilder.ForVisibility(path.Key, next);
        if (destination.Length > 512 || await db.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete])
            .AnyAsync(other => other.Id != before.Id && EF.Property<string>(other, "TenantId") == tenant &&
                (other.StorageKey == destination || other.StorageKey == before.StorageKey), token).ConfigureAwait(false))
        {
            throw Denied();
        }
    }

    private async Task<FileAssetDto> ApplyAsync(FileAsset before, Visibility next, FileRequest caller,
        IFileAccessPolicy policy, CancellationToken token)
    {
        var revision = FileGrant.Version(before);
        bool Decide(FileAsset current)
        {
            token.ThrowIfCancellationRequested();
            caller.Recheck(db, currentUser);
            if (current.IsDeleted || current.DeletedOnUtc.HasValue ||
                db.Entry(current).Property<string>("TenantId").CurrentValue != caller.Tenant)
            {
                throw FileRequest.Missing();
            }

            // The policy is asynchronous. Bind its answer to the exact version reloaded under FOR UPDATE.
            if (current.Status != before.Status || current.ScanStatus != before.ScanStatus ||
                FileGrant.Version(current) != revision || FileRequest.Resolve(policies, current) != policy)
            {
                throw Denied();
            }

            current.ChangeVisibility(next);
            // A historical key can require a physical move even when visibility is unchanged.
            return true;
        }

        void CheckCaller(object? sender, SavingChangesEventArgs args)
        {
            caller.Recheck(db, currentUser);
            if (next == Visibility.Public && policy.RequiresPrivateFiles)
            {
                throw Denied();
            }
        }

        caller.Recheck(db, currentUser);
        FileRequest.RequireCleanContext(db);
        db.SavingChanges += CheckCaller;
        try
        {
            var committed = await relocator.ApplyAsync(before.Id, Decide, token).ConfigureAwait(false)
                ?? throw FileRequest.Missing();
            caller.Recheck(db, currentUser);
            return FileAssetMapper.Project(committed, caller.Tenant, storage);
        }
        finally
        {
            db.SavingChanges -= CheckCaller;
        }
    }

    private static CustomException Denied() =>
        new ForbiddenException("not allowed to change this file's visibility")
            .Localized<FilesResources>("Files.NotAllowedToChangeVisibility");
}
