namespace GhaylStack.Modules.Identity;

public sealed class TenantGraceOptions
{
    public const string SectionName = "Billing";

    public int GracePeriodDays { get; set; } = 7;
}
