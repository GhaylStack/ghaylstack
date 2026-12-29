using GhaylStack.Framework.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Catalog.Data;

public sealed partial class CatalogDbInitializer(CatalogDbContext dbContext, ILogger<CatalogDbInitializer> logger)
    : IDbInitializer
{
    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        var pending = await dbContext.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false);
        if (!pending.Any())
        {
            return;
        }

        await dbContext.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        Applied(logger);
    }

    public Task SeedAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Catalog database migrations completed.")]
    private static partial void Applied(ILogger logger);
}
