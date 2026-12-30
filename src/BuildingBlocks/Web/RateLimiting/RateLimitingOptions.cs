namespace GhaylStack.Framework.Web.RateLimiting;

public sealed class RateLimitingOptions
{
    public bool Enabled { get; set; } = true;

    public FixedWindowPolicyOptions Tenant { get; set; } = PerMinute(1000);
    public FixedWindowPolicyOptions User { get; set; } = PerMinute(200);
    public FixedWindowPolicyOptions Ip { get; set; } = PerMinute(300);
    public FixedWindowPolicyOptions Auth { get; set; } = PerMinute(10);

    private static FixedWindowPolicyOptions PerMinute(int permits) => new()
    {
        WindowSeconds = 60,
        QueueLimit = 0,
        PermitLimit = permits
    };
}
