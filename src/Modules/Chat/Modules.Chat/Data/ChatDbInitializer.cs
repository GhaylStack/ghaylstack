using GhaylStack.Framework.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Chat.Data;

public sealed partial class ChatDbInitializer(ChatDbContext dbContext, ILogger<ChatDbInitializer> logger) : IDbInitializer
{
    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        var pending = await dbContext.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false);
        if (!pending.Any())
        {
            return;
        }

        await dbContext.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        MigrationsApplied(logger);
    }

    public Task SeedAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applied pending Chat database migrations.")]
    private static partial void MigrationsApplied(ILogger logger);
}
