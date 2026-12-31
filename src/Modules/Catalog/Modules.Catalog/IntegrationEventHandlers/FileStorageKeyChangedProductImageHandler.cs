using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Domain;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.IntegrationEventHandlers;

public sealed class FileStorageKeyChangedProductImageHandler(CatalogDbContext db)
    : IIntegrationEventHandler<FileStorageKeyChangedIntegrationEvent>
{
    public async Task HandleAsync(FileStorageKeyChangedIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event, nameof(@event));
        if (!string.Equals(@event.OwnerType, "Product", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(@event.Source, "Files", StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(@event.TenantId)
            || @event.FileAssetId == Guid.Empty
            || string.IsNullOrWhiteSpace(@event.OldStorageKey)
            || string.IsNullOrWhiteSpace(@event.NewStorageKey)
            || (@event.NewPublicUrl is not null && @event.Visibility != Visibility.Public)
            || !string.Equals(@event.TenantId, db.TenantInfo?.Id, StringComparison.Ordinal))
        {
            return;
        }

        // ProductId is the entire foreign key. Require a tenant-filtered match on both sides.
        var products = db.Products.IgnoreQueryFilters([QueryFilters.SoftDelete]);
        if (@event.OwnerId is Guid ownerId)
        {
            products = products.Where(product => product.Id == ownerId);
        }

        var images = await db.Set<ProductImage>()
            .AsTracking()
            .Where(image => image.FileAssetId == @event.FileAssetId
                && products.Any(product => product.Id == image.ProductId))
            .ToListAsync(ct);

        bool changed = false;
        foreach (var image in images)
        {
            if (image.Url.Contains('?') || image.Url.Contains('#'))
            {
                continue;
            }

            var candidate = @event.ResolveUrl(image.Url);
            if (candidate is null || string.Equals(candidate, image.Url, StringComparison.Ordinal)
                || !IsAllowedUrl(candidate))
            {
                continue;
            }

            image.ReplaceUrl(candidate);
            changed = true;
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    private static bool IsAllowedUrl(string candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)
            || candidate.Any(char.IsControl)
            || candidate.Contains('\\')
            || candidate.TrimStart().StartsWith("//", StringComparison.Ordinal)
            || !Uri.TryCreate(candidate, UriKind.RelativeOrAbsolute, out var uri))
        {
            return false;
        }

        return !uri.IsAbsoluteUri
            || (uri.UserInfo.Length == 0 && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps));
    }
}
