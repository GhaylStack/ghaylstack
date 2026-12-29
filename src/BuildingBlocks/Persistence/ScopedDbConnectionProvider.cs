using System.Data.Common;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace GhaylStack.Framework.Persistence;

public sealed class ScopedDbConnectionProvider : IScopedDbConnectionProvider, IAsyncDisposable, IDisposable
{
    private readonly Lock _gate = new();
    private Dictionary<(string Provider, string Target), DbConnection>? _pool = [];

    public DbConnection GetConnection(string dbProvider, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dbProvider);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        // Normalize only the provider. Database names and credentials can be case sensitive.
        var key = (Provider: dbProvider.ToUpperInvariant(), Target: connectionString);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_pool is null, this);
            if (_pool.TryGetValue(key, out var current))
            {
                return current;
            }

            DbConnection connection = key.Provider switch
            {
                DbProviders.PostgreSQL => new NpgsqlConnection(connectionString),
                DbProviders.MSSQL => new SqlConnection(connectionString),
                _ => throw new InvalidOperationException("Unsupported database provider.")
            };
            _pool.Add(key, connection);
            return connection;
        }
    }

    public void Dispose()
    {
        foreach (var connection in Release())
        {
            connection.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var connection in Release())
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    private DbConnection[] Release()
    {
        lock (_gate)
        {
            var connections = _pool;
            _pool = null;
            return connections?.Values.ToArray() ?? [];
        }
    }
}
