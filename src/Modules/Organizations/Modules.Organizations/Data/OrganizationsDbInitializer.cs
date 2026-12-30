using GhaylStack.Framework.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Organizations.Data;

public sealed partial class OrganizationsDbInitializer(
    OrganizationsDbContext dbContext,
    ILogger<OrganizationsDbInitializer> logger) : IDbInitializer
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
        // Departments and membership always originate from the tenant.
        cancellationToken.ThrowIfCancellationRequested();
        return Task.CompletedTask;
    }

    [LoggerMessage(1, LogLevel.Information, "Applied pending organization migrations.")]
    private static partial void ReportMigration(ILogger logger);
}
