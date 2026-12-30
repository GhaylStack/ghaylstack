using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Contracts.v1.Queries;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Localization;
using GhaylStack.Modules.Files.Services;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Files.Features.v1.ListTrashedFiles;

/// <summary>Tenant trash metadata for the endpoint protected by FilesPermissions.ViewTrash.</summary>
public sealed class ListTrashedFilesQueryHandler(FilesDbContext db, FileAccessPolicyRegistry? policies = null)
    : IQueryHandler<ListTrashedFilesQuery, PagedResponse<FileAssetDto>>
{
    public async ValueTask<PagedResponse<FileAssetDto>> Handle(ListTrashedFilesQuery q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        cancellationToken.ThrowIfCancellationRequested();

        var tenantId = db.TenantInfo?.Id;
        if (string.IsNullOrWhiteSpace(tenantId))
        {
            throw new NotFoundException().Localized<FilesResources>("Files.FileNotFound");
        }

        var page = Math.Max(1, q.PageNumber);
        var size = q.PageSize is >= 1 and <= 200 ? q.PageSize : 20;
        if (policies is null)
        {
            return new PagedResponse<FileAssetDto> { Items = [], PageNumber = page, PageSize = size };
        }

        var deleted = db.FileAssets.AsNoTracking().IgnoreQueryFilters([QueryFilters.SoftDelete])
            .Where(file => file.IsDeleted && EF.Property<string>(file, "TenantId") == tenantId);

        // Resolve stored spellings with the registry's ordinal comparer before counting or paging.
        var names = await deleted.Select(file => file.OwnerType).Distinct()
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var allowed = names.Where(name => policies.ForGenericListing(name) is not null).ToArray();
        var visible = deleted.Where(file => allowed.Contains(file.OwnerType));
        var count = await visible.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var offset = (long)(page - 1) * size;
        var items = new List<FileAssetDto>(size);
        if (offset < count && offset <= int.MaxValue)
        {
            var rows = await visible.OrderByDescending(file => file.DeletedOnUtc.HasValue)
                .ThenByDescending(file => file.DeletedOnUtc).ThenBy(file => file.Id)
                .Skip((int)offset).Take(size).ToListAsync(cancellationToken).ConfigureAwait(false);

            foreach (var row in rows)
            {
                if (policies.ForGenericListing(row.OwnerType) is not null)
                {
                    items.Add(FileListing.Describe(row));
                }
            }
        }

        return new PagedResponse<FileAssetDto>
        {
            Items = items.AsReadOnly(),
            PageNumber = page,
            PageSize = size,
            TotalCount = count,
            TotalPages = (int)Math.Min(int.MaxValue, count == 0 ? 0 : 1 + ((count - 1) / size))
        };
    }
}
