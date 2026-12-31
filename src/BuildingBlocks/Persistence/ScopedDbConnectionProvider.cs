using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.Data.SqlClient;
using Npgsql;

namespace GhaylStack.Framework.Persistence;

/// <summary>Owns the connections borrowed by contexts in a single service scope.</summary>
public sealed class ScopedDbConnectionProvider : IScopedDbConnectionProvider, IDisposable, IAsyncDisposable
{
    private readonly Lock _gate = new();

    // Tuple equality compares both strings ordinally. A null map marks a released scope.
    private Dictionary<(string Provider, string Target), DbConnection>? _connections = new();

    /// <summary>Returns the scope's connection without opening it or changing its current state.</summary>
    public DbConnection GetConnection(string dbProvider, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dbProvider);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var key = (Provider: dbProvider.ToUpperInvariant(), Target: connectionString);
        lock (_gate)
        {
            var connections = _connections;
            ObjectDisposedException.ThrowIf(connections is null, this);

            if (connections.TryGetValue(key, out var existing))
            {
                return existing;
            }

            // Serialize creation with release so even competing first requests have one owner.
            DbConnection created = key.Provider switch
            {
                DbProviders.PostgreSQL => new NpgsqlConnection(key.Target),
                DbProviders.MSSQL => new SqlConnection(key.Target),
                _ => throw new InvalidOperationException("Unsupported database provider.")
            };

            connections.Add(key, created);
            return created;
        }
    }

    /// <summary>Releases the connections owned by this scope.</summary>
    public void Dispose()
    {
        foreach (var connection in DetachConnections())
        {
            connection.Dispose();
        }
    }

    /// <summary>Releases each owned connection asynchronously in sequence.</summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var connection in DetachConnections())
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    private IEnumerable<DbConnection> DetachConnections()
    {
        lock (_gate)
        {
            // Transfer ownership before calling any driver code, including on the failure path.
            var detached = _connections;
            _connections = null;
            return detached is null ? Array.Empty<DbConnection>() : detached.Values;
        }
    }
}
