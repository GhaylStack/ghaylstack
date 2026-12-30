using System.Collections.ObjectModel;
using System.Globalization;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Contracts.v1.Queries;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Localization;
using GhaylStack.Modules.Files.Services;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Files.Features.v1.ListMyFiles;

public sealed class ListMyFilesQueryHandler(
    FilesDbContext db,
    ICurrentUser currentUser,
    IStorageService storage,
    FileAccessPolicyRegistry? policies = null)
    : IQueryHandler<ListMyFilesQuery, ReadOnlyCollection<FileAssetDto>>
{
    public async ValueTask<ReadOnlyCollection<FileAssetDto>> Handle(ListMyFilesQuery q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        cancellationToken.ThrowIfCancellationRequested();

        var userId = currentUser.IsAuthenticated() ? currentUser.GetUserId() : Guid.Empty;
        if (userId == Guid.Empty)
        {
            throw new UnauthorizedException().Localized("Error.NoCurrentUser");
        }

        var tenantId = db.TenantInfo?.Id;
        if (string.IsNullOrWhiteSpace(tenantId) || !string.Equals(currentUser.GetTenant(), tenantId, StringComparison.Ordinal))
        {
            throw new NotFoundException().Localized<FilesResources>("Files.FileNotFound");
        }

        var size = Math.Clamp(q.PageSize, 1, 100);
        var result = new List<FileAssetDto>(size);
        if (policies is null)
        {
            return result.AsReadOnly();
        }

        var actor = userId.ToString("D", CultureInfo.InvariantCulture);
        var files = db.FileAssets.AsNoTracking().Where(file =>
            EF.Property<string>(file, "TenantId") == tenantId
            && !file.IsDeleted && file.Status == FileAssetStatus.Available && file.ScanStatus == ScanStatus.Clean
            && file.CreatedByUserId == actor
            && (file.Visibility == Visibility.Public || file.Visibility == Visibility.Private));

        // An owner may deny individual rows. Only granted rows consume positions on the requested page.
        var skip = (long)(Math.Max(q.Page, 1) - 1) * size;
        if (skip > 0 && skip >= await files.LongCountAsync(cancellationToken).ConfigureAwait(false))
        {
            return result.AsReadOnly();
        }

        const int window = 100;
        FileAsset? last = null;
        while (result.Count < size)
        {
            var remaining = last is null ? files : files.Where(file => file.CreatedAtUtc < last.CreatedAtUtc
                || (file.CreatedAtUtc == last.CreatedAtUtc && file.Id.CompareTo(last.Id) > 0));
            var candidates = await remaining.OrderByDescending(file => file.CreatedAtUtc).ThenBy(file => file.Id)
                .Take(window).ToListAsync(cancellationToken).ConfigureAwait(false);

            foreach (var file in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var readable = await IsReadableAsync(file, actor, tenantId, policies, cancellationToken).ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (!readable)
                {
                    continue;
                }

                if (skip > 0)
                {
                    skip--;
                    continue;
                }

                var url = file.Visibility == Visibility.Public ? storage.BuildPublicUrl(file.StorageKey) : null;
                result.Add(FileListing.Describe(file, url));
                if (result.Count == size)
                {
                    return result.AsReadOnly();
                }
            }

            if (candidates.Count < window)
            {
                break;
            }

            last = candidates[^1];
        }

        return result.AsReadOnly();
    }

    private static Task<bool> IsReadableAsync(
        FileAsset file,
        string actor,
        string tenantId,
        FileAccessPolicyRegistry registry,
        CancellationToken cancellationToken)
    {
        if (!string.Equals(file.CreatedByUserId, actor, StringComparison.Ordinal)
            || registry.ForGenericListing(file.OwnerType) is not { } policy
            || (file.Visibility == Visibility.Public && !FileListing.MatchesPublicKey(file, tenantId, rooted: true)))
        {
            return Task.FromResult(false);
        }

        var context = new FileAccessContext(file.Id, file.OwnerType, file.OwnerId, file.CreatedByUserId, (int)file.Visibility);
        return policy.CanReadAsync(context, actor, cancellationToken);
    }
}
