using System.Data;
using System.Net;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Localization;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Catalog.Features.v1.Categories;

internal static class CategoryChanges
{
    internal static CustomException MissingParent(Guid parentId) =>
        new NotFoundException($"Parent category {parentId} not found.")
            .Localized<CatalogResources>("Catalog.ParentCategoryNotFound", [parentId]);

    internal static CustomException SelfParent() =>
        new CustomException("A category cannot be its own parent.", errors: null, HttpStatusCode.BadRequest)
            .Localized<CatalogResources>("Catalog.CategoryCannotBeOwnParent");

    internal static CustomException ParentCycle() =>
        new CustomException("Setting this parent would create a cycle.", errors: null, HttpStatusCode.BadRequest)
            .Localized<CatalogResources>("Catalog.CategoryParentCycle");

    // A pair of individually valid parent edits can form a cycle when committed
    // concurrently. Keep graph validation and its single save in one transaction.
    internal static async Task<TResult> ChangeHierarchyAsync<TResult>(
        this CatalogDbContext db, Func<CancellationToken, Task<TResult>> stage, CancellationToken cancellationToken)
    {
        var database = db.Database;
        if (!database.IsRelational() || database.CurrentTransaction != null
            || System.Transactions.Transaction.Current != null)
        {
            var result = await stage(cancellationToken).ConfigureAwait(false);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return result;
        }

        var writeStarted = false;
        return await database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            if (writeStarted)
            {
                throw new InvalidOperationException("A category transaction has an unconfirmed outcome.");
            }

            var transaction = await database.BeginTransactionAsync(IsolationLevel.Serializable, token)
                .ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                var result = await stage(token).ConfigureAwait(false);
                writeStarted = true;
                await db.SaveChangesAsync(token).ConfigureAwait(false);
                await transaction.CommitAsync(token).ConfigureAwait(false);
                return result;
            }
        }, cancellationToken).ConfigureAwait(false);
    }
}
