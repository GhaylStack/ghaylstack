using System.Data.Common;

namespace GhaylStack.Framework.Eventing.Abstractions;

/// <summary>
/// Optional capability for producers requiring an atomic write and outbox
/// append. The caller owns the transaction and its lifetime.
/// </summary>
public interface ITransactionalOutboxWriter : IOutboxWriter
{
    /// <summary>True only when AddAsync will join this exact live transaction.</summary>
    bool IsEnlistedIn(DbTransaction transaction);
}
