using GhaylStack.Framework.Shared.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace GhaylStack.Framework.Jobs;

[System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1812",
    Justification = "Registered by Jobs.Extensions with AddHostedService and created by the service provider.")]
internal sealed class HangfireStaleLockCleanupService(
    IConfiguration configuration,
    ILogger<HangfireStaleLockCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken).ConfigureAwait(false);

        try
        {
            var settings = configuration.GetSection(nameof(DatabaseOptions)).Get<DatabaseOptions>();
            if (settings is null || !string.Equals(settings.Provider, "POSTGRESQL", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(settings.ConnectionString))
            {
                return;
            }

            // Age alone cannot distinguish an abandoned lock from a live long-running job.
            // Reclamation requires provider-verified expiry and an atomic check of the same owner.
            const string query = """
                SELECT count(*)
                FROM hangfire."lock"
                WHERE acquired < CURRENT_TIMESTAMP - INTERVAL '5 minutes'
                """;
            await using var connection = new NpgsqlConnection(settings.ConnectionString);
            await connection.OpenAsync(stoppingToken).ConfigureAwait(false);
            await using var command = new NpgsqlCommand(query, connection) { CommandTimeout = 5 };
            if (await command.ExecuteScalarAsync(stoppingToken).ConfigureAwait(false) is long count && count > 0)
            {
                logger.LogWarning("Retained {Count} older Hangfire locks because ownership is unverified.", count);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            stoppingToken.ThrowIfCancellationRequested();
            // Provider exception messages can include credentials and job arguments.
            logger.LogDebug("Could not inspect Hangfire locks during startup.");
        }
    }
}
