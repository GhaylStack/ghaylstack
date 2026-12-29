using GhaylStack.Framework.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Tickets.Data;

public sealed class TicketsDbInitializer(
    TicketsDbContext dbContext,
    ILogger<TicketsDbInitializer> logger) : IDbInitializer
{
    private static readonly Action<ILogger, Exception?> LogApplied =
        LoggerMessage.Define(LogLevel.Information, default, "Applied pending Tickets migrations.");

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
