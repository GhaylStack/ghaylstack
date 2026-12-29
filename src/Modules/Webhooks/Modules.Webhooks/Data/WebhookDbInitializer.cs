using GhaylStack.Framework.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Webhooks.Data;

public sealed partial class WebhookDbInitializer(
    WebhookDbContext dbContext,
    ILogger<WebhookDbInitializer> logger) : IDbInitializer
{
    // Called by DbMigrator. The request host never applies schema changes.
    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        var database = dbContext.Database;
        var pending = await database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false);
        if (pending.Any())
        {
            Migrating(logger);
            await database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public Task SeedAsync(CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;

    [LoggerMessage(1, LogLevel.Information, "Applying pending webhook migrations.")]
    private static partial void Migrating(ILogger logger);
}
