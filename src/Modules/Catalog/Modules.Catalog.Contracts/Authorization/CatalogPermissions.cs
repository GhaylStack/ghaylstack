using GhaylStack.Framework.Shared.Constants;

namespace GhaylStack.Modules.Catalog.Contracts.Authorization;

public static class CatalogPermissions
{
    public static class Brands
    {
        public const string Resource = "Catalog.Brands";
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string Create = Prefix + ActionConstants.Create;
        public const string Update = Prefix + ActionConstants.Update;
        public const string Delete = Prefix + ActionConstants.Delete;
        public const string Restore = Prefix + nameof(Restore);
    }

    public static class Categories
    {
        public const string Resource = "Catalog.Categories";
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string Create = Prefix + ActionConstants.Create;
        public const string Update = Prefix + ActionConstants.Update;
        public const string Delete = Prefix + ActionConstants.Delete;
        public const string Restore = Prefix + nameof(Restore);
    }

    public static class Products
    {
        public const string Resource = "Catalog.Products";
        private const string Prefix = "Permissions." + Resource + ".";

        public const string View = Prefix + ActionConstants.View;
        public const string Create = Prefix + ActionConstants.Create;
        public const string Update = Prefix + ActionConstants.Update;
        public const string Delete = Prefix + ActionConstants.Delete;
        public const string Restore = Prefix + nameof(Restore);
        public const string AdjustStock = Prefix + nameof(AdjustStock);
    }

    public static IReadOnlyList<GhaylPermission> All { get; } =
    [
        new("View brands", nameof(Brands.View), Brands.Resource, IsBasic: true),
        new("Create brands", nameof(Brands.Create), Brands.Resource),
        new("Edit brands", nameof(Brands.Update), Brands.Resource),
        new("Delete brands", nameof(Brands.Delete), Brands.Resource),
        new("Restore deleted brands", nameof(Brands.Restore), Brands.Resource),

        new("View categories", nameof(Categories.View), Categories.Resource, IsBasic: true),
        new("Create categories", nameof(Categories.Create), Categories.Resource),
        new("Edit categories", nameof(Categories.Update), Categories.Resource),
        new("Delete categories", nameof(Categories.Delete), Categories.Resource),
        new("Restore deleted categories", nameof(Categories.Restore), Categories.Resource),

        new("View products", nameof(Products.View), Products.Resource, IsBasic: true),
        new("Create products", nameof(Products.Create), Products.Resource),
        new("Edit products", nameof(Products.Update), Products.Resource),
        new("Delete products", nameof(Products.Delete), Products.Resource),
        new("Restore deleted products", nameof(Products.Restore), Products.Resource),
        new("Adjust product stock levels", nameof(Products.AdjustStock), Products.Resource),
    ];
}
