using GhaylStack.Framework.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Files.Data;

public sealed class FilesDbInitializer(FilesDbContext dbContext, ILogger<FilesDbInitializer> logger) : IDbInitializer
{
    private static readonly Action<ILogger, Exception?> Applied = LoggerMessage.Define(
        LogLevel.Information, new EventId(1840, nameof(Applied)), "Applied pending Files database migrations.");

    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pending = await dbContext.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false);
        if (pending.Any())
        {
            await dbContext.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
            Applied(logger, null);
        }
    }

    public Task SeedAsync(CancellationToken cancellationToken) =>
        cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask;
}
