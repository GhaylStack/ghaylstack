using GhaylStack.Framework.Core.Domain;
using GhaylStack.Modules.Catalog.Domain;

namespace GhaylStack.Modules.Catalog.Data;

public static class CatalogSeedData
{
    private const string Acme = "Acme Goods";
    private const string Contoso = "Contoso Studio";
    private const string Northwind = "Northwind";
    private const string Fabrikam = "Fabrikam";

    public static IReadOnlyList<Brand> BuildBrands() =>
    [
        Brand.Create(Acme, "Simple layers for changing weather.", null),
        Brand.Create(Contoso, "Small-space furniture and lighting for the home.", null),
        Brand.Create(Northwind, "Camping gear designed to travel light.", null),
        Brand.Create(Fabrikam, "Hand and power tools for the home workshop.", null)
    ];

    public static (IReadOnlyList<Category> Roots, IReadOnlyList<Category> Children) BuildCategories()
    {
        List<Category> roots = [];
        List<Category> children = [];

        AddFamily("Apparel", "Everyday clothing", "Tops", "Outerwear");
        AddFamily("Home & Living", "Furnishings for the home", "Furniture", "Lighting");
        AddFamily("Outdoor", "Equipment for days outside", "Camping");
        AddFamily("Tools", "Workshop essentials", "Hand Tools", "Power Tools");

        return (roots, children);

        void AddFamily(string name, string description, params ReadOnlySpan<string> sections)
        {
            var parent = Category.Create(name, description, null);
            roots.Add(parent);
            foreach (string section in sections)
            {
                children.Add(Category.Create(section, $"{description} / {section}", parent.Id));
            }
        }
    }

    public static IReadOnlyList<Product> BuildProducts(
        IReadOnlyDictionary<string, Brand> brandsByName,
        IReadOnlyDictionary<string, Category> categoriesByName,
        string currency = Money.DefaultCurrency)
    {
        ArgumentNullException.ThrowIfNull(brandsByName);
        ArgumentNullException.ThrowIfNull(categoriesByName);

        return
        [
            Item("ACM-TS-001", Acme, "Tops", 24m, 150,
                "Harbor Pocket Tee", "A relaxed cotton T-shirt with a stitched chest pocket."),
            Item("ACM-HD-002", Acme, "Outerwear", 68m, 60,
                "Slate Pullover Hoodie", "Brushed fleece with a roomy hood and ribbed cuffs."),
            Item("CON-CH-101", Contoso, "Furniture", 489m, 12,
                "Alder Reading Chair", "A low oak frame with a deep upholstered seat."),
            Item("CON-LP-102", Contoso, "Lighting", 189m, 24,
                "Arc Desk Lamp", "A pivoting shade directs light across a small desk."),
            Item("NW-TN-201", Northwind, "Camping", 279m, 35,
                "Ridge Two-Person Tent", "A compact shelter with two mesh doors and a removable rainfly."),
            Item("NW-SB-202", Northwind, "Camping", 219m, 28,
                "Meadow Sleeping Bag", "A tapered sleeping bag with a soft lining and drawcord hood."),
            Item("FAB-DR-301", Fabrikam, "Power Tools", 159m, 80,
                "Compact Cordless Drill", "A two-speed drill with a keyless chuck for quick bit changes."),
            Item("FAB-WS-302", Fabrikam, "Hand Tools", 72m, 120,
                "Metric Wrench Set", "Combination wrenches in a roll with marked pockets."),
            Item("FAB-CS-303", Fabrikam, "Power Tools", 129m, 45,
                "Workshop Circular Saw", "A compact saw with adjustable depth for cutting timber panels."),
            Item("ACM-JK-003", Acme, "Outerwear", 189m, 40,
                "Breakwater Shell Jacket", "A light hooded shell with a storm flap and zipped side pockets.")
        ];

        Product Item(string sku, string brand, string category, decimal amount, int stock,
            string name, string description) =>
            Product.Create(sku, name, description, brandsByName[brand].Id, categoriesByName[category].Id,
                new Money(amount, currency), stock);
    }
}
