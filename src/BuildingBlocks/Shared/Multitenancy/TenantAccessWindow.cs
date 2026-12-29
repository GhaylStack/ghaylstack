namespace GhaylStack.Framework.Shared.Multitenancy;

/// <summary>Apply the billing calendar consistently to tenant requests and file admission.</summary>
public sealed class TenantAccessWindow(int graceDays)
{
    public static DateTime LastValidInstant(DateTime validUntil, int days)
    {
        var start = DateTime.SpecifyKind(validUntil, DateTimeKind.Utc);
        if (days > (DateTime.MaxValue - start).Days)
        {
            return DateTime.SpecifyKind(DateTime.MaxValue, DateTimeKind.Utc);
        }

        return days > 0 ? start.AddDays(days) : start;
    }

    public bool Allows(AppTenantInfo tenant, DateTime utcNow) =>
        tenant is { IsActive: true } && !string.IsNullOrWhiteSpace(tenant.Id) &&
        (tenant.Id == MultitenancyConstants.Root.Id || utcNow <= LastValidInstant(tenant.ValidUpto, graceDays));

    /// <summary>A ticket's exclusive expiry may never exceed the inclusive billing window by more than one tick.</summary>
    public DateTimeOffset TicketDeadline(AppTenantInfo tenant)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        if (tenant.Id == MultitenancyConstants.Root.Id)
        {
            return DateTimeOffset.MaxValue;
        }

        var end = LastValidInstant(tenant.ValidUpto, graceDays);
        return end == DateTime.MaxValue ? DateTimeOffset.MaxValue : new DateTimeOffset(end.AddTicks(1));
    }
}
