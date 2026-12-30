namespace GhaylStack.Modules.Identity;

/// <summary>Supplies the billing grace period used when checking tenant access at sign-in.</summary>
public sealed class TenantGraceOptions
{
    public const string SectionName = "Billing";

    public int GracePeriodDays { get; set; } = 7;
}
