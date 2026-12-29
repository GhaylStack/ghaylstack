using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GhaylStack.Framework.Persistence;

/// <summary>Allows another context in the same scope to join the exact connection's transaction.</summary>
public sealed class AmbientDbTransactionRegistry : IDbTransactionInterceptor
{
    private readonly Lock _gate = new();
    private readonly Dictionary<DbConnection, DbTransaction> _active = new(ReferenceEqualityComparer.Instance);

    public DbTransaction? Find(DbConnection connection)
    {
        lock (_gate)
        {
            return connection is null ? null : _active.GetValueOrDefault(connection);
        }
    }

    public DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
        => Track(connection, result);

    public ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection, TransactionEndEventData eventData, DbTransaction result,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(Track(connection, result));

    public DbTransaction TransactionUsed(DbConnection connection, TransactionEventData eventData, DbTransaction result)
        => Track(connection, result);

    public ValueTask<DbTransaction> TransactionUsedAsync(
        DbConnection connection, TransactionEventData eventData, DbTransaction result,
        CancellationToken cancellationToken = default)
        => ValueTask.FromResult(Track(connection, result));

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
        => Complete(transaction);

    public Task TransactionCommittedAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        => Complete(transaction);

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData)
        => Complete(transaction);

    public Task TransactionRolledBackAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
        => Complete(transaction);

    public void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData)
        => Complete(transaction);

    public Task TransactionFailedAsync(
        DbTransaction transaction, TransactionErrorEventData eventData, CancellationToken cancellationToken = default)
        => Complete(transaction);

    private DbTransaction Track(DbConnection connection, DbTransaction transaction)
    {
        lock (_gate)
        {
            _active[connection] = transaction;
            return transaction;
        }
    }

    private Task Complete(DbTransaction transaction)
    {
        // ADO.NET can detach the connection before notifying EF. Match the transaction
        // itself so late callbacks cannot remove a successor on the same connection.
        lock (_gate)
        {
            foreach (var (connection, current) in _active)
            {
                if (ReferenceEquals(current, transaction))
                {
                    _active.Remove(connection);
                    break;
                }
            }
        }

        return Task.CompletedTask;
    }
}
