namespace GhaylStack.Modules.Identity.Contracts.DTOs;

public sealed class PasswordExpiryStatusDto
{
    public bool IsExpired { get; set; }

    public bool IsExpiringWithinWarningPeriod { get; set; }

    public int DaysUntilExpiry { get; set; }

    public DateTime? ExpiryDate { get; set; }

    public string Status => (IsExpired, IsExpiringWithinWarningPeriod) switch
    {
        (true, _) => "Expired",
        (_, true) => "Expiring Soon",
        _ => "Valid",
    };
}
