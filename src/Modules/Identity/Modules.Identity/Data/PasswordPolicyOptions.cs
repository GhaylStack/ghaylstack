namespace GhaylStack.Modules.Identity.Data;

/// <summary>Controls password reuse checks and the timing of expiry reminders.</summary>
public class PasswordPolicyOptions
{
    /// <summary>A nonpositive count disables comparison with prior passwords.</summary>
    public int PasswordHistoryCount { get; set; } = 5;

    public int PasswordExpiryDays { get; set; } = 90;

    public int PasswordExpiryWarningDays { get; set; } = 14;

    public bool EnforcePasswordExpiry { get; set; } = true;
}
