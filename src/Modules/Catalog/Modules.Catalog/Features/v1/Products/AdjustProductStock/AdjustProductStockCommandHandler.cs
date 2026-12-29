using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Catalog.Contracts.v1.Products;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Localization;
using Mediator;
using Microsoft.EntityFrameworkCore;
using System.Data;
using System.Net;

namespace GhaylStack.Modules.Catalog.Features.v1.Products.AdjustProductStock;

public sealed class AdjustProductStockCommandHandler(CatalogDbContext dbContext)
    : ICommandHandler<AdjustProductStockCommand, int>
{
    public async ValueTask<int> Handle(AdjustProductStockCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var database = dbContext.Database;
        if (!database.IsRelational() || database.CurrentTransaction != null
            || System.Transactions.Transaction.Current != null)
        {
            var current = await ApplyAsync(command, cancellationToken).ConfigureAwait(false);
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return current;
        }

        // A fresh transaction owns the row lock until the aggregate and its event are saved.
        var writeStarted = false;
        return await database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            // A transport failure during commit leaves the outcome unknown. Replaying a
            // delta in this state could apply it twice.
            if (writeStarted)
            {
                throw new InvalidOperationException("A stock transaction has an unconfirmed outcome.");
            }

            var isolation = database.IsNpgsql() ? IsolationLevel.ReadCommitted : IsolationLevel.Serializable;
            var transaction = await database.BeginTransactionAsync(isolation, token).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var stock = await ApplyAsync(command, token).ConfigureAwait(false);
                writeStarted = true;
                await dbContext.SaveChangesAsync(token).ConfigureAwait(false);
                await transaction.CommitAsync(token).ConfigureAwait(false);
                return stock;
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    private async Task<int> ApplyAsync(AdjustProductStockCommand command, CancellationToken cancellationToken)
    {
        if (dbContext.Database.IsNpgsql())
        {
            var tenantId = dbContext.TenantInfo?.Id;
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                throw CatalogErrors.MissingProduct(command.ProductId);
            }

            await dbContext.Database.ExecuteSqlAsync($"""
                SELECT "Id" FROM catalog."Products"
                WHERE "Id" = {command.ProductId} AND "TenantId" = {tenantId} AND NOT "IsDeleted"
                FOR UPDATE
                """, cancellationToken).ConfigureAwait(false);
        }

        // EF can reuse an earlier tracked entity. Read the authoritative quantity
        // in the same query so that a stale local snapshot cannot lose a write.
        var snapshot = await dbContext.Products.Where(p => p.Id == command.ProductId)
            .Select(p => new { Product = p, p.Stock })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false)
            ?? throw CatalogErrors.MissingProduct(command.ProductId);
        var product = snapshot.Product;
        if (product.Stock != snapshot.Stock)
        {
            var stock = dbContext.Entry(product).Property(p => p.Stock);
            stock.OriginalValue = snapshot.Stock;
            stock.CurrentValue = snapshot.Stock;
        }

        try
        {
            product.AdjustStock(command.Delta);
        }
        catch (InvalidOperationException error)
        {
            throw new CustomException(error.Message, error, HttpStatusCode.Conflict)
                .Localized<CatalogResources>("Catalog.StockAdjustmentNegative", [command.Delta, snapshot.Stock]);
        }

        return product.Stock;
    }
}
