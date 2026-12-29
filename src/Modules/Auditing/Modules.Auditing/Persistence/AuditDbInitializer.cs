using GhaylStack.Framework.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Auditing.Persistence;

internal sealed class AuditDbInitializer(ILogger<AuditDbInitializer> logger, AuditDbContext context) : IDbInitializer
{
    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        var pending = await context.Database.GetPendingMigrationsAsync(cancellationToken);
        if (!pending.Any())
        {
            return;
        }

        await context.Database.MigrateAsync(cancellationToken);
        if (logger.IsEnabled(LogLevel.Information))
        {
            // A context instance identifies this migration run without publishing a tenant identifier.
            logger.LogInformation("Applied auditing migrations for database context {ContextId}",
                context.ContextId.InstanceId);
        }
    }

    public Task SeedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
