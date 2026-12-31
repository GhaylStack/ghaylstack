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
        var message = @event ?? throw new ArgumentNullException(nameof(@event));
        if (!string.Equals(message.OwnerType, "Product", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(message.Source, "Files", StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(message.TenantId)
            || message.FileAssetId == Guid.Empty
            || string.IsNullOrWhiteSpace(message.OldStorageKey)
            || string.IsNullOrWhiteSpace(message.NewStorageKey)
            || (message.NewPublicUrl is not null && message.Visibility != Visibility.Public)
            || !string.Equals(message.TenantId, db.TenantInfo?.Id, StringComparison.Ordinal))
        {
            return;
        }

        // ProductId is the entire foreign key. Require a tenant-filtered match on both sides.
        var products = db.Products.IgnoreQueryFilters([QueryFilters.SoftDelete]);
        if (message.OwnerId is Guid ownerId)
        {
            products = products.Where(product => product.Id == ownerId);
        }

        var images = await db.Set<ProductImage>()
            .AsTracking()
            .Where(image => image.FileAssetId == message.FileAssetId
                && products.Any(product => product.Id == image.ProductId))
            .ToListAsync(ct);

        bool changed = false;
        foreach (var image in images)
        {
            if (image.Url.Contains('?', StringComparison.Ordinal) || image.Url.Contains('#', StringComparison.Ordinal))
            {
                continue;
            }

            var candidate = message.ResolveUrl(image.Url);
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
            || candidate.Contains('\\', StringComparison.Ordinal)
            || candidate.TrimStart().StartsWith("//", StringComparison.Ordinal)
            || !Uri.TryCreate(candidate, UriKind.RelativeOrAbsolute, out var uri))
        {
            return false;
        }

        return !uri.IsAbsoluteUri
            || (uri.UserInfo.Length == 0 && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps));
    }
}
