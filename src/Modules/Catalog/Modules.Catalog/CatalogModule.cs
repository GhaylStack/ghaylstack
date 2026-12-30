using Asp.Versioning;
using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Catalog.Authorization;
using GhaylStack.Modules.Catalog.Contracts.Authorization;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Features.v1.Brands.CreateBrand;
using GhaylStack.Modules.Catalog.Features.v1.Brands.DeleteBrand;
using GhaylStack.Modules.Catalog.Features.v1.Brands.GetBrandById;
using GhaylStack.Modules.Catalog.Features.v1.Brands.ListTrashedBrands;
using GhaylStack.Modules.Catalog.Features.v1.Brands.RestoreBrand;
using GhaylStack.Modules.Catalog.Features.v1.Brands.SearchBrands;
using GhaylStack.Modules.Catalog.Features.v1.Brands.UpdateBrand;
using GhaylStack.Modules.Catalog.Features.v1.Categories.CreateCategory;
using GhaylStack.Modules.Catalog.Features.v1.Categories.DeleteCategory;
using GhaylStack.Modules.Catalog.Features.v1.Categories.GetCategoryById;
using GhaylStack.Modules.Catalog.Features.v1.Categories.GetCategoryTree;
using GhaylStack.Modules.Catalog.Features.v1.Categories.ListTrashedCategories;
using GhaylStack.Modules.Catalog.Features.v1.Categories.RestoreCategory;
using GhaylStack.Modules.Catalog.Features.v1.Categories.SearchCategories;
using GhaylStack.Modules.Catalog.Features.v1.Categories.UpdateCategory;
using GhaylStack.Modules.Catalog.Features.v1.Products.AddProductImage;
using GhaylStack.Modules.Catalog.Features.v1.Products.AdjustProductStock;
using GhaylStack.Modules.Catalog.Features.v1.Products.ChangeProductPrice;
using GhaylStack.Modules.Catalog.Features.v1.Products.CreateProduct;
using GhaylStack.Modules.Catalog.Features.v1.Products.DeleteProduct;
using GhaylStack.Modules.Catalog.Features.v1.Products.GetProductById;
using GhaylStack.Modules.Catalog.Features.v1.Products.ListTrashedProducts;
using GhaylStack.Modules.Catalog.Features.v1.Products.RemoveProductImage;
using GhaylStack.Modules.Catalog.Features.v1.Products.ReorderProductImages;
using GhaylStack.Modules.Catalog.Features.v1.Products.RestoreProduct;
using GhaylStack.Modules.Catalog.Features.v1.Products.SearchProducts;
using GhaylStack.Modules.Catalog.Features.v1.Products.SetProductThumbnail;
using GhaylStack.Modules.Catalog.Features.v1.Products.UpdateProduct;
using GhaylStack.Modules.Files.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

[assembly: GhaylModule(typeof(GhaylStack.Modules.Catalog.CatalogModule), 600)]

namespace GhaylStack.Modules.Catalog;

public sealed class CatalogModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        PermissionConstants.Register(CatalogPermissions.All);

        var services = builder.Services;
        services.AddGhaylDbContext<CatalogDbContext>();
        services.AddScoped<IDbInitializer, CatalogDbInitializer>();
        services.AddHealthChecks().AddDbContextCheck<CatalogDbContext>("db:catalog", HealthStatus.Unhealthy);
        services.AddScoped<IFileAccessPolicy, ProductFileAccessPolicy>();
        services.AddIntegrationEventHandlers(typeof(CatalogModule).Assembly);
    }

    public void ConfigureMiddleware(IApplicationBuilder app)
    {
        // Catalog uses the common tenant and authorization middleware.
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var version = new ApiVersion(1);
        var versions = endpoints.NewApiVersionSet().HasApiVersion(version).ReportApiVersions().Build();
        var catalog = endpoints.MapGroup("api/v{version:apiVersion}/catalog")
            .WithApiVersionSet(versions)
            .MapToApiVersion(version)
            .WithTags("Catalog")
            .RequireAuthorization();

        catalog.MapSearchBrandsEndpoint();
        catalog.MapGetBrandByIdEndpoint();
        catalog.MapCreateBrandEndpoint();
        catalog.MapUpdateBrandEndpoint();
        catalog.MapDeleteBrandEndpoint();
        catalog.MapListTrashedBrandsEndpoint();
        catalog.MapRestoreBrandEndpoint();

        catalog.MapGetCategoryTreeEndpoint();
        catalog.MapSearchCategoriesEndpoint();
        catalog.MapGetCategoryByIdEndpoint();
        catalog.MapCreateCategoryEndpoint();
        catalog.MapUpdateCategoryEndpoint();
        catalog.MapDeleteCategoryEndpoint();
        catalog.MapListTrashedCategoriesEndpoint();
        catalog.MapRestoreCategoryEndpoint();

        catalog.MapSearchProductsEndpoint();
        catalog.MapGetProductByIdEndpoint();
        catalog.MapCreateProductEndpoint();
        catalog.MapUpdateProductEndpoint();
        catalog.MapChangeProductPriceEndpoint();
        catalog.MapAdjustProductStockEndpoint();
        catalog.MapDeleteProductEndpoint();
        catalog.MapListTrashedProductsEndpoint();
        catalog.MapRestoreProductEndpoint();

        catalog.MapAddProductImageEndpoint();
        catalog.MapRemoveProductImageEndpoint();
        catalog.MapReorderProductImagesEndpoint();
        catalog.MapSetProductThumbnailEndpoint();
    }
}
