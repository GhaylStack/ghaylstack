using System;
using System.Collections.Generic;
using System.Linq;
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

    private Product(string normalizedSku, Money price, int stock, ProductDetails details)
        : this()
    {
        Id = Guid.CreateVersion7();
        Sku = normalizedSku;
        Price = price;
        Stock = stock;
        ApplyDetails(details);

        var created = DomainEvent.Create((eventId, time) =>
            new ProductCreatedDomainEvent(Id, Sku, Name, eventId, time));
        CreatedAtUtc = created.OccurredOnUtc.UtcDateTime;
        AddDomainEvent(created);
    }

    public string Sku { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string Slug { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public Guid BrandId { get; private set; }
    public Guid CategoryId { get; private set; }
    public Money Price { get; private set; } = null!;
    public int Stock { get; private set; }
    public bool IsActive { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTimeOffset? DeletedOnUtc { get; private set; }
    public string? DeletedBy { get; private set; }

    public IReadOnlyList<ProductImage> Images => _imageView;
    public string? ThumbnailUrl => _images.FirstOrDefault(image => image.IsThumbnail)?.Url;

    public static Product Create(
        string sku,
        string name,
        string? description,
        Guid brandId,
        Guid categoryId,
        Money price,
        int stock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sku);
        ArgumentNullException.ThrowIfNull(price);
        ValidateAmount(price.Amount, nameof(price));
        ArgumentOutOfRangeException.ThrowIfNegative(stock);

        var details = new ProductDetails(name, description, brandId, categoryId, isActive: true);
        return new Product(sku.Trim().ToUpperInvariant(), price, stock, details);
    }

    public void Update(string name, string? description, Guid brandId, Guid categoryId, bool isActive)
    {
        var details = new ProductDetails(name, description, brandId, categoryId, isActive);
        ApplyDetails(details);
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

        var changed = DomainEvent.Create((id, time) =>
            new ProductPriceChangedDomainEvent(Id, Price.Amount, newPrice.Amount, newPrice.Currency, id, time));
        Price = newPrice;
        UpdatedAtUtc = changed.OccurredOnUtc.UtcDateTime;
        AddDomainEvent(changed);
    }

    public void AdjustStock(int delta)
    {
        long result = (long)Stock + delta;
        if (result is < 0 or > int.MaxValue)
        {
            throw new InvalidOperationException("The adjustment would put stock outside its supported range.");
        }

        var adjusted = DomainEvent.Create((id, time) =>
            new ProductStockAdjustedDomainEvent(Id, Stock, (int)result, delta, id, time));
        Stock = (int)result;
        UpdatedAtUtc = adjusted.OccurredOnUtc.UtcDateTime;
        AddDomainEvent(adjusted);
    }

    public void Restore()
    {
        if (!IsDeleted)
        {
            return;
        }

        IsDeleted = false;
        DeletedOnUtc = null;
        DeletedBy = null;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public ProductImage AddImage(Guid? fileAssetId, string url)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(url);
        bool first = _images.Count == 0;
        int rank = first ? 0 : checked(_images.Max(image => image.SortOrder) + 1);
        var image = ProductImage.Create(Id, fileAssetId, url.Trim(), first, rank);
        _images.Add(image);
        UpdatedAtUtc = DateTime.UtcNow;
        return image;
    }

    public void RemoveImage(Guid imageId)
    {
        var image = FindImage(imageId);
        _images.Remove(image);
        if (image.IsThumbnail)
        {
            _images.MinBy(remaining => remaining.SortOrder)?.MarkThumbnail(true);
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
            image.MarkThumbnail(ReferenceEquals(image, selected));
        }

        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void ReorderImages(IReadOnlyList<Guid> orderedImageIds)
    {
        ArgumentNullException.ThrowIfNull(orderedImageIds);

        // Compute every rank before changing the images. A repeated ID consumes another position.
        var ranks = _images.ToDictionary(image => image.Id, _ => -1);
        long position = 0;
        foreach (var id in orderedImageIds)
        {
            if (ranks.ContainsKey(id))
            {
                ranks[id] = checked((int)position++);
            }
        }

        foreach (var image in _images.OrderBy(image => image.SortOrder))
        {
            if (ranks[image.Id] < 0)
            {
                ranks[image.Id] = checked((int)position++);
            }
        }

        foreach (var image in _images)
        {
            image.SetSortOrder(ranks[image.Id]);
        }

        UpdatedAtUtc = DateTime.UtcNow;
    }

    private ProductImage FindImage(Guid imageId) =>
        _images.Find(image => image.Id == imageId)
        ?? throw new InvalidOperationException("The image does not belong to this product.");

    private static void ValidateAmount(decimal amount, string parameter)
    {
        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(parameter, amount, "A price cannot be negative.");
        }
    }

    private void ApplyDetails(in ProductDetails details)
    {
        Name = details.Name;
        Slug = details.Slug;
        Description = details.Description;
        BrandId = details.BrandId;
        CategoryId = details.CategoryId;
        IsActive = details.IsActive;
    }

    // Prepare all editable fields together before allocating an identity or changing an existing product.
    private readonly record struct ProductDetails
    {
        public ProductDetails(string name, string? description, Guid brandId, Guid categoryId, bool isActive)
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

        public string Name { get; }
        public string Slug { get; }
        public string? Description { get; }
        public Guid BrandId { get; }
        public Guid CategoryId { get; }
        public bool IsActive { get; }

        private static string BuildSlug(string name)
        {
            var result = new StringBuilder(name.Length);
            bool separator = false;
            foreach (var scalar in name.EnumerateRunes())
            {
                if (!Rune.IsLetterOrDigit(scalar))
                {
                    separator = result.Length != 0;
                    continue;
                }

                if (separator)
                {
                    result.Append('-');
                    separator = false;
                }

                result.Append(Rune.ToLowerInvariant(scalar));
            }

            return result.ToString();
        }
    }
}
