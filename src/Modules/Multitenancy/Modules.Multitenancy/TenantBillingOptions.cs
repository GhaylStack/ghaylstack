namespace GhaylStack.Modules.Multitenancy;

public sealed class TenantBillingOptions
{
    public const string SectionName = "Billing";

    public string DefaultPlanKey { get; set; } = "free";

    public int GracePeriodDays { get; set; } = 7;

    public int ExpiryNotificationLeadDays { get; set; } = 7;
}
