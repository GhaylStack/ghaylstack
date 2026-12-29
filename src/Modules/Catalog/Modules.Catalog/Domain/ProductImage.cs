using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Catalog.Domain;

public sealed class ProductImage : BaseEntity<Guid>
{
    private ProductImage() { }

    public Guid ProductId { get; private set; }
    public Guid? FileAssetId { get; private set; }
    public string Url { get; private set; } = string.Empty;
    public bool IsThumbnail { get; private set; }
    public int SortOrder { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    internal static ProductImage Create(Guid productId, Guid? fileAssetId, string url, bool isThumbnail, int sortOrder)
    {
        var image = new ProductImage
        {
            Id = Guid.CreateVersion7(),
            CreatedAtUtc = DateTime.UtcNow,
            ProductId = productId,
            FileAssetId = fileAssetId,
            SortOrder = sortOrder,
            IsThumbnail = isThumbnail
        };
        image.ReplaceUrl(url);
        return image;
    }

    internal void MarkThumbnail(bool value) => IsThumbnail = value;

    internal void SetSortOrder(int order) => SortOrder = order;

    internal void ReplaceUrl(string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        Url = url.Trim();
    }
}
