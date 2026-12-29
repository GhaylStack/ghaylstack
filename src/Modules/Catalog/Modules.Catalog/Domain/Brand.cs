using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Catalog.Domain;

public sealed class Brand : AggregateRoot<Guid>, ISoftDeletable
{
    private Brand() { }

    public string Name { get; private set; } = string.Empty;
    public string Slug { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public string? LogoUrl { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTimeOffset? DeletedOnUtc { get; private set; }
    public string? DeletedBy { get; private set; }

    public static Brand Create(string name, string? description, string? logoUrl)
    {
        var brand = new Brand { Id = Guid.CreateVersion7(), CreatedAtUtc = DateTime.UtcNow };
        brand.Describe(name, description, logoUrl);
        return brand;
    }

    public void Update(string name, string? description, string? logoUrl)
    {
        Describe(name, description, logoUrl);
        UpdatedAtUtc = DateTime.UtcNow;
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

    private void Describe(string name, string? description, string? logoUrl)
    {
        (Name, Slug) = CatalogName.Normalize(name);
        Description = description?.Trim();
        LogoUrl = logoUrl?.Trim();
    }
}
