using GhaylStack.Framework.Shared.Quota;

namespace GhaylStack.Framework.Quota;

public sealed record QuotaCheckResult(
    bool Allowed,
    QuotaResource Resource,
    long CurrentUsage,
    long Limit,
    DateTimeOffset? ResetAtUtc)
{
    public static QuotaCheckResult Unlimited(QuotaResource resource, long currentUsage)
        => new(true, resource, currentUsage, long.MaxValue, null);
}

/// <summary>A failed proposal retains the exact pre-charge snapshot.</summary>
internal readonly record struct CounterDecision(bool Accepted, long Usage)
{
    internal static CounterDecision Propose(long current, long amount, long limit)
    {
        // A mathematically excessive finite proposal is a denial even when its sum
        // would not fit a long. No accepted counter can wrap in either direction.
        var proposed = (Int128)current + amount;
        return limit != long.MaxValue && proposed > limit
            ? new(false, current)
            : new(true, checked((long)proposed));
    }
}
