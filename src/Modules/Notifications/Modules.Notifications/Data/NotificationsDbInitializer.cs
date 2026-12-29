using GhaylStack.Framework.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Notifications.Data;

public sealed class NotificationsDbInitializer(
    NotificationsDbContext dbContext,
    ILogger<NotificationsDbInitializer> logger) : IDbInitializer
{
    private static readonly Action<ILogger, Exception?> LogApplied =
        LoggerMessage.Define(LogLevel.Information, default, "Applied pending Notifications migrations.");

    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        var database = dbContext.Database;
        var pending = await database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false);
        if (!pending.Any())
        {
            return;
        }

        await database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        LogApplied(logger, null);
    }

    public Task SeedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
