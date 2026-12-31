using System;
using GhaylStack.Framework.Shared.Quota;

namespace GhaylStack.Framework.Quota;

public sealed record QuotaCheckResult(
    bool Allowed,
    QuotaResource Resource,
    long CurrentUsage,
    long Limit,
    DateTimeOffset? ResetAtUtc)
{
    internal const long UnlimitedLimit = long.MaxValue;

    public static QuotaCheckResult Unlimited(QuotaResource resource, long currentUsage) =>
        new(true, resource, currentUsage, UnlimitedLimit, null);
}

internal readonly record struct CounterDecision(bool Accepted, long Usage)
{
    internal static CounterDecision Propose(long current, long amount, long limit)
    {
        // A finite limit can reject a proposal before its balance needs to fit in storage.
        Int128 proposed = (Int128)current + amount;
        if (limit != QuotaCheckResult.UnlimitedLimit && proposed > limit)
        {
            return new(false, current);
        }

        return new(true, checked((long)proposed));
    }
}
