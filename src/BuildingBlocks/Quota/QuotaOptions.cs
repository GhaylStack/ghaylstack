using GhaylStack.Framework.Shared.Quota;

namespace GhaylStack.Framework.Quota;

public sealed class QuotaOptions
{
    public bool Enabled { get; set; } = true;
    public string? Redis { get; set; }
    public string? KeyPrefix { get; set; }
    public int PeriodCounterRetentionDays { get; set; } = 90;
    public string DefaultPlan { get; set; } = "free";
    public bool ExemptRootTenant { get; set; } = true;

    public Dictionary<string, Dictionary<QuotaResource, long>> Plans { get; }
        = new(StringComparer.OrdinalIgnoreCase);
}
