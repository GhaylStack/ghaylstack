using System.Collections.Concurrent;

namespace GhaylStack.Framework.Quota;

/// <summary>One process-wide set of balances shared across scoped services.</summary>
public sealed class InMemoryQuotaStore : IQuotaCounters
{
    public ConcurrentDictionary<string, long> Counters { get; } = new(StringComparer.Ordinal);

    ValueTask<long> IQuotaCounters.ReadAsync(QuotaCounter counter, bool forAdmission, CancellationToken ct)
        => ValueTask.FromResult(Counters.GetValueOrDefault(counter.Key));

    ValueTask<CounterDecision> IQuotaCounters.ApplyAsync(
        QuotaCounter counter, long amount, long limit, CancellationToken ct)
    {
        // Only a successful compare-and-swap publishes a charge. On contention, recompute
        // from the new balance. A refusal never exposes a temporary over-limit value.
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var found = Counters.TryGetValue(counter.Key, out var current);
            var decision = CounterDecision.Propose(current, amount, limit);
            if (!decision.Accepted)
            {
                return ValueTask.FromResult(decision);
            }

            var stored = found
                ? Counters.TryUpdate(counter.Key, decision.Usage, current)
                : Counters.TryAdd(counter.Key, decision.Usage);
            if (stored)
            {
                return ValueTask.FromResult(decision);
            }
        }
    }
}
