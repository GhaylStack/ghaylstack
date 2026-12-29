using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Contracts.v1.Queries;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Features.v1.Internal;
using GhaylStack.Modules.Files.Services;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Files.Features.v1.GetFileMetadata;

public sealed class GetFileMetadataQueryHandler(
    FilesDbContext db,
    FileAccessPolicyRegistry policies,
    ICurrentUser currentUser,
    IStorageService storage) : IQueryHandler<GetFileMetadataQuery, FileAssetDto>
{
    public async ValueTask<FileAssetDto> Handle(GetFileMetadataQuery q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        cancellationToken.ThrowIfCancellationRequested();
        var caller = FileRequest.Capture(db, currentUser);
        var file = await db.FileAssets.AsNoTracking().SingleOrDefaultAsync(
            asset => asset.Id == q.FileAssetId && EF.Property<string>(asset, "TenantId") == caller.Tenant &&
                !asset.IsDeleted && asset.DeletedOnUtc == null, cancellationToken).ConfigureAwait(false)
            ?? throw FileRequest.Missing();

        caller.Recheck(db, currentUser);
        var policy = FileRequest.Resolve(policies, file);
        var ready = file.Status == FileAssetStatus.Available && file.ScanStatus == ScanStatus.Clean;
        if (policy is null || (!ready && file.CreatedByUserId != caller.Actor) ||
            !await policy.CanReadAsync(FileRequest.Context(file), caller.Actor, cancellationToken).ConfigureAwait(false))
        {
            throw FileRequest.Missing();
        }

        cancellationToken.ThrowIfCancellationRequested();
        caller.Recheck(db, currentUser);
        return policy.RequiresPrivateFiles ? file.ToDto() : FileAssetMapper.Project(file, caller.Tenant, storage);
    }
}
