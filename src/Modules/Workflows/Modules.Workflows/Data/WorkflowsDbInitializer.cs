using GhaylStack.Framework.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Workflows.Data;

public sealed partial class WorkflowsDbInitializer(
    WorkflowsDbContext dbContext,
    ILogger<WorkflowsDbInitializer> logger) : IDbInitializer
{
    public async Task MigrateAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var database = dbContext.Database;
        var pending = await database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false);
        if (!pending.Any())
        {
            return;
        }

        await database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        ReportMigration(logger);
    }

    public Task SeedAsync(CancellationToken cancellationToken)
    {
        // No workflow definitions or jobs are provisioned during deployment.
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    [LoggerMessage(1, LogLevel.Information, "Applied pending workflow migrations.")]
    private static partial void ReportMigration(ILogger logger);
}
