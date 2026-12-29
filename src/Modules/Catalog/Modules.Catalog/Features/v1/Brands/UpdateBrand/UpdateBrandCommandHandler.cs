using GhaylStack.Modules.Catalog.Contracts.v1.Brands;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Domain;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Brands.UpdateBrand;

public sealed class UpdateBrandCommandHandler(CatalogDbContext dbContext)
    : ICommandHandler<UpdateBrandCommand, Guid>
{
    public async ValueTask<Guid> Handle(UpdateBrandCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var brand = await dbContext.Brands.RequireBrandAsync(command.BrandId, cancellationToken).ConfigureAwait(false);
        var slug = CatalogName.Normalize(command.Name).Slug;
        if (await dbContext.Brands.AnyAsync(b => b.Id != brand.Id && b.Slug == slug, cancellationToken)
            .ConfigureAwait(false))
        {
            throw CatalogErrors.AnotherBrandNameAlreadyExists(command.Name);
        }

        brand.Update(command.Name, command.Description, command.LogoUrl);
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return brand.Id;
    }
}
