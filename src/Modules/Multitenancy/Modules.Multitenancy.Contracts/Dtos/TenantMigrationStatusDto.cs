using System.Globalization;

namespace GhaylStack.Modules.Multitenancy.Contracts.Dtos;

public sealed class TenantMigrationStatusDto
{
    public string TenantId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime? ValidUpto { get; set; }
    public bool HasPendingMigrations { get; set; }
    public string? Provider { get; set; }
    public string? LastAppliedMigration { get; set; }
    public IReadOnlyCollection<string> PendingMigrations { get; set; } = [];

    /// <summary>Provider diagnostics can contain credentials. Keep only a public failure notice.</summary>
    public string? Error
    {
        get;
        set => field = string.IsNullOrEmpty(value) ? value : InspectionFailed;
    }

    private static string InspectionFailed => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar"
        ? "تعذّر التحقق من حالة ترحيل قاعدة البيانات."
        : "The database migration status could not be checked.";
}
