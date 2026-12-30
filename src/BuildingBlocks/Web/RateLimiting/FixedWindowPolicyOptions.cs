namespace GhaylStack.Framework.Web.RateLimiting;

/// <summary>Request allowance and queue capacity for one fixed-window rate limit.</summary>
public sealed class FixedWindowPolicyOptions
{
    public int PermitLimit { get; set; } = 100;

    public int WindowSeconds { get; set; } = 60;

    public int QueueLimit { get; set; }
}
