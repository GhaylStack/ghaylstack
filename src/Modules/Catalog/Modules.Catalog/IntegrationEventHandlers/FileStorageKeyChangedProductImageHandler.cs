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
        ArgumentNullException.ThrowIfNull(@event);
        if (!IsApplicable(@event))
        {
            return;
        }

        // Retain the tenant filters on both sides. Restorable products also
        // need to follow file moves while they are in the trash.
        var owners = db.Products.IgnoreQueryFilters([QueryFilters.SoftDelete]);
        if (@event.OwnerId is Guid ownerId)
        {
            owners = owners.Where(product => product.Id == ownerId);
        }

        var images = await db.Set<ProductImage>()
            .Where(image => image.FileAssetId == @event.FileAssetId
                && owners.Any(product => product.Id == image.ProductId))
            .ToListAsync(ct).ConfigureAwait(false);

        var changed = false;
        foreach (var image in images)
        {
            var url = @event.ResolveUrl(image.Url);
            if (IsUsableUrl(url) && !string.Equals(url, image.Url, StringComparison.Ordinal))
            {
                image.ReplaceUrl(url!);
                changed = true;
            }
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
    }

    private bool IsApplicable(FileStorageKeyChangedIntegrationEvent message) =>
        string.Equals(message.OwnerType, "Product", StringComparison.OrdinalIgnoreCase)
        && string.Equals(message.Source, "Files", StringComparison.Ordinal)
        && !string.IsNullOrWhiteSpace(message.TenantId)
        && string.Equals(message.TenantId, db.TenantInfo?.Id, StringComparison.Ordinal)
        && message.FileAssetId != Guid.Empty
        && !string.IsNullOrWhiteSpace(message.OldStorageKey)
        && !string.IsNullOrWhiteSpace(message.NewStorageKey)
        && (message.NewPublicUrl == null || message.Visibility == Visibility.Public);

    private static bool IsUsableUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Any(char.IsControl)
            || url.Contains('\\', StringComparison.Ordinal) || url.StartsWith("//", StringComparison.Ordinal))
        {
            return false;
        }

        if (!Uri.TryCreate(url, UriKind.RelativeOrAbsolute, out var location))
        {
            return false;
        }

        return !location.IsAbsoluteUri || (location.UserInfo.Length == 0
            && (location.Scheme == Uri.UriSchemeHttps || location.Scheme == Uri.UriSchemeHttp));
    }
}
