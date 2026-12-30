using System.Data.Common;
using GhaylStack.Framework.Eventing.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GhaylStack.Framework.Eventing.Outbox;

public sealed partial class EfCoreOutboxStore : ITransactionalOutboxWriter
{
    bool ITransactionalOutboxWriter.IsEnlistedIn(DbTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        if (ambientTransactions is null || !dbContext.Database.IsRelational())
        {
            return false;
        }

        // Check the same physical connection and scoped registry used by AddAsync.
        var connection = dbContext.Database.GetDbConnection();
        var current = dbContext.Database.CurrentTransaction;
        return ReferenceEquals(connection, transaction.Connection)
            && ReferenceEquals(transaction, ambientTransactions.Find(connection))
            && (current is null || ReferenceEquals(current.GetDbTransaction(), transaction));
    }
}
