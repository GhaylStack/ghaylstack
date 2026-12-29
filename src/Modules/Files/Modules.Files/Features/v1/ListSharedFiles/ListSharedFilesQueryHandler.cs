using System.Collections.ObjectModel;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Contracts.v1.Queries;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Features.v1.Internal;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Files.Features.v1.ListSharedFiles;

public sealed class ListSharedFilesQueryHandler(FilesDbContext db, IStorageService storage)
    : IQueryHandler<ListSharedFilesQuery, ReadOnlyCollection<FileAssetDto>>
{
    public async ValueTask<ReadOnlyCollection<FileAssetDto>> Handle(ListSharedFilesQuery q,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = db.TenantInfo?.Id;
        if (string.IsNullOrWhiteSpace(tenant))
        {
            throw FileRequest.Missing();
        }

        var count = Math.Clamp(q.PageSize, 1, 100);
        var offset = (int)Math.Min(int.MaxValue, (Math.Max(1L, q.Page) - 1) * count);
        var entries = await db.FileAssets.AsNoTracking()
            .Where(file => EF.Property<string>(file, "TenantId") == tenant &&
                !file.IsDeleted && file.DeletedOnUtc == null && file.Visibility == Visibility.Public &&
                file.Status == FileAssetStatus.Available && file.ScanStatus == ScanStatus.Clean &&
                (file.OwnerType == "MyFiles" || file.OwnerType == "User"))
            .OrderByDescending(file => file.CreatedAtUtc)
            .Skip(offset)
            .Take(count)
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        if (db.TenantInfo?.Id != tenant)
        {
            throw FileRequest.Missing();
        }

        return entries.ConvertAll(file => FileAssetMapper.Project(file, tenant, storage)).AsReadOnly();
    }
}
