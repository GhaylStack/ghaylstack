using GhaylStack.Framework.Shared.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;

namespace GhaylStack.Framework.Persistence;

public sealed partial class ConnectionStringValidator(
    IOptions<DatabaseOptions> dbSettings,
    ILogger<ConnectionStringValidator> logger) : IConnectionStringValidator
{
    public bool TryValidate(string connectionString, string? dbProvider = null)
    {
        var provider = string.IsNullOrWhiteSpace(dbProvider) ? dbSettings.Value.Provider : dbProvider;
        try
        {
            if (string.Equals(provider, DbProviders.PostgreSQL, StringComparison.OrdinalIgnoreCase))
            {
                _ = new NpgsqlConnectionStringBuilder(connectionString);
            }
            else if (string.Equals(provider, DbProviders.MSSQL, StringComparison.OrdinalIgnoreCase))
            {
                _ = new SqlConnectionStringBuilder(connectionString);
            }

            return true;
        }
        catch (Exception error) when (error is ArgumentException or FormatException or OverflowException)
        {
            // Builder exceptions can include fragments of the input.
            LogInvalidSyntax(logger);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Database connection string syntax is invalid.")]
    private static partial void LogInvalidSyntax(ILogger logger);
}
