using System.Globalization;
using GhaylStack.Framework.Shared.Quota;

namespace GhaylStack.Framework.Quota;

internal static class QuotaPeriodValidator
{
    public static void Validate(int year, int month)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(year, 2000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(year, 2100);
        ArgumentOutOfRangeException.ThrowIfLessThan(month, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(month, 12);
    }
}

/// <summary>One UTC snapshot determines the address, the reset and the retention boundary.</summary>
internal readonly record struct QuotaCounter(QuotaResource Resource, string Key, DateTimeOffset? ResetAtUtc)
{
    internal static QuotaCounter Current(string tenantId, QuotaResource resource, TimeProvider clock)
    {
        if (resource == QuotaResource.StorageBytes)
        {
            return new(resource, $"quota:{tenantId}:StorageBytes", null);
        }

        if (resource != QuotaResource.ApiCalls)
        {
            throw new ArgumentOutOfRangeException(nameof(resource));
        }

        var now = clock.GetUtcNow().UtcDateTime;
        return Monthly(tenantId, now.Year, now.Month);
    }

    internal static QuotaCounter Monthly(string tenantId, int year, int month)
    {
        var start = new DateTimeOffset(year, month, 1, 0, 0, 0, TimeSpan.Zero);
        string key = string.Create(CultureInfo.InvariantCulture, $"quota:{tenantId}:ApiCalls:{year:D4}{month:D2}");
        return new(QuotaResource.ApiCalls, key, start.AddMonths(1));
    }
}
