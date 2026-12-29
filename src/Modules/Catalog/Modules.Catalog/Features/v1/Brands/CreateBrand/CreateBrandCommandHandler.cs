using GhaylStack.Modules.Catalog.Contracts.v1.Brands;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Domain;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.CreateBrand;

public sealed class CreateBrandCommandHandler(CatalogDbContext dbContext)
    : ICommandHandler<CreateBrandCommand, Guid>
{
    public async ValueTask<Guid> Handle(CreateBrandCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var brand = Brand.Create(command.Name, command.Description, command.LogoUrl);
        if (await dbContext.Brands.AnyAsync(b => b.Slug == brand.Slug, cancellationToken).ConfigureAwait(false))
        {
            throw CatalogErrors.BrandNameAlreadyExists(command.Name);
        }

        dbContext.Brands.Add(brand);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return brand.Id;
    }
}
