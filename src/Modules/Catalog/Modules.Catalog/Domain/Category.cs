using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Catalog.Domain;

public sealed class Category : AggregateRoot<Guid>, ISoftDeletable
{
    private Category() { }

    public string Name { get; private set; } = string.Empty;
    public string Slug { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public Guid? ParentCategoryId { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }
    public bool IsDeleted { get; private set; }
    public DateTimeOffset? DeletedOnUtc { get; private set; }
    public string? DeletedBy { get; private set; }

    public static Category Create(string name, string? description, Guid? parentCategoryId)
    {
        var category = new Category { Id = Guid.CreateVersion7(), CreatedAtUtc = DateTime.UtcNow };
        category.SetDetails(name, description, parentCategoryId);
        return category;
    }

    public void Update(string name, string? description, Guid? parentCategoryId)
    {
        if (parentCategoryId == Id)
        {
            throw new InvalidOperationException("A category cannot be its own parent.");
        }

        SetDetails(name, description, parentCategoryId);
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

    private void SetDetails(string name, string? description, Guid? parentCategoryId)
    {
        (Name, Slug) = CatalogName.Normalize(name);
        Description = description?.Trim();
        ParentCategoryId = parentCategoryId;
    }
}
