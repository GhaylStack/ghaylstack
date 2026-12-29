using System.Text;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Catalog.Domain.Events;

namespace GhaylStack.Modules.Catalog.Domain;

public sealed class Product : AggregateRoot<Guid>, ISoftDeletable
{
    private readonly List<ProductImage> _images = [];
    private readonly IReadOnlyList<ProductImage> _imageView;

    private Product()
    {
        _imageView = _images.AsReadOnly();
    }

    public string Sku { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public string Slug { get; private set; } = null!;
    public string? Description { get; private set; }
    public Guid BrandId { get; private set; }
    public Guid CategoryId { get; private set; }
    public Money Price { get; private set; } = null!;
    public int Stock { get; private set; }
    public bool IsActive { get; private set; }
    public IReadOnlyList<ProductImage> Images => _imageView;
    public string? ThumbnailUrl => _images.Find(image => image.IsThumbnail)?.Url;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTimeOffset? DeletedOnUtc { get; private set; }
    public string? DeletedBy { get; private set; }

    public static Product Create(
        string sku, string name, string? description, Guid brandId, Guid categoryId, Money price, int stock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sku);
        ArgumentNullException.ThrowIfNull(price);
        ValidateAmount(price.Amount, nameof(price));
        ArgumentOutOfRangeException.ThrowIfNegative(stock);

        var product = new Product
        {
            Id = Guid.CreateVersion7(),
            Sku = sku.Trim().ToUpperInvariant(),
            Price = price,
            Stock = stock
        };
        product.SetDetails(name, description, brandId, categoryId, isActive: true);
        var created = DomainEvent.Create((id, at) =>
            new ProductCreatedDomainEvent(product.Id, product.Sku, product.Name, id, at));
        product.CreatedAtUtc = created.OccurredOnUtc.UtcDateTime;
        product.AddDomainEvent(created);
        return product;
    }

    public void Update(string name, string? description, Guid brandId, Guid categoryId, bool isActive)
    {
        SetDetails(name, description, brandId, categoryId, isActive);
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void ChangePrice(Money newPrice)
    {
        ArgumentNullException.ThrowIfNull(newPrice);
        ValidateAmount(newPrice.Amount, nameof(newPrice));
        if (Price == newPrice)
        {
            return;
        }

        var changed = DomainEvent.Create((id, at) =>
            new ProductPriceChangedDomainEvent(Id, Price.Amount, newPrice.Amount, newPrice.Currency, id, at));
        Price = newPrice;
        UpdatedAtUtc = changed.OccurredOnUtc.UtcDateTime;
        AddDomainEvent(changed);
    }

    public void AdjustStock(int delta)
    {
        long balance = (long)Stock + delta;
        if (balance is < 0 or > int.MaxValue)
        {
            throw new InvalidOperationException("The adjustment would put stock outside its supported range.");
        }

        var adjusted = DomainEvent.Create((id, at) =>
            new ProductStockAdjustedDomainEvent(Id, Stock, (int)balance, delta, id, at));
        Stock = (int)balance;
        UpdatedAtUtc = adjusted.OccurredOnUtc.UtcDateTime;
        AddDomainEvent(adjusted);
    }

    public ProductImage AddImage(Guid? fileAssetId, string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        var first = _images.Count == 0;
        var rank = first ? 0 : checked(_images.Max(image => image.SortOrder) + 1);
        var image = ProductImage.Create(Id, fileAssetId, url.Trim(), first, rank);
        _images.Add(image);
        UpdatedAtUtc = DateTime.UtcNow;
        return image;
    }

    public void RemoveImage(Guid imageId)
    {
        var image = FindImage(imageId);
        _images.Remove(image);
        if (image.IsThumbnail && _images.MinBy(item => item.SortOrder) is { } next)
        {
            next.MarkThumbnail(true);
        }

        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void SetThumbnail(Guid imageId)
    {
        var selected = FindImage(imageId);
        if (selected.IsThumbnail)
        {
            return;
        }

        foreach (var image in _images)
        {
            image.MarkThumbnail(image.Id == selected.Id);
        }

        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void ReorderImages(IReadOnlyList<Guid> orderedImageIds)
    {
        ArgumentNullException.ThrowIfNull(orderedImageIds);
        // Every known occurrence consumes a rank, including repetitions. Keep the
        // last assigned rank without reordering the tracked navigation itself.
        var ranks = _images.ToDictionary(image => image.Id, _ => -1);
        var next = 0;
        foreach (var id in orderedImageIds.Where(ranks.ContainsKey))
        {
            ranks[id] = next++;
        }

        foreach (var image in _images.OrderBy(item => item.SortOrder))
        {
            int rank = ranks[image.Id];
            image.SetSortOrder(rank < 0 ? next++ : rank);
        }

        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void Restore()
    {
        if (!IsDeleted)
        {
            return;
        }

        IsDeleted = false;
        DeletedBy = null;
        DeletedOnUtc = null;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    private void SetDetails(string name, string? description, Guid brandId, Guid categoryId, bool isActive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (brandId == Guid.Empty)
        {
            throw new ArgumentException("A brand is required.", nameof(brandId));
        }

        if (categoryId == Guid.Empty)
        {
            throw new ArgumentException("A category is required.", nameof(categoryId));
        }

        Name = name.Trim();
        Slug = BuildSlug(Name);
        Description = description?.Trim();
        BrandId = brandId;
        CategoryId = categoryId;
        IsActive = isActive;
    }

    private static string BuildSlug(string name)
    {
        var result = new StringBuilder(name.Length);
        var separator = false;
        foreach (var rune in name.EnumerateRunes())
        {
            if (!Rune.IsLetterOrDigit(rune))
            {
                separator = result.Length != 0;
                continue;
            }

            if (separator)
            {
                result.Append('-');
                separator = false;
            }

            result.Append(Rune.ToLowerInvariant(rune));
        }

        return result.ToString();
    }

    private static void ValidateAmount(decimal amount, string parameterName)
    {
        if (amount < 0m)
        {
            throw new ArgumentOutOfRangeException(parameterName, amount, "A price cannot be negative.");
        }
    }

    private ProductImage FindImage(Guid imageId)
        => _images.Find(image => image.Id == imageId)
            ?? throw new InvalidOperationException("The image does not belong to this product.");
}
