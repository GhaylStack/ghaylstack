using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Multitenancy.Domain;

public class TenantTheme : BaseEntity<Guid>, IHasTenant, IAuditableEntity
{
    private TenantTheme() => ResetToDefaults();

    public string TenantId { get; private set; } = string.Empty;
    public string PrimaryColor { get; set; } = string.Empty;
    public string SecondaryColor { get; set; } = string.Empty;
    public string TertiaryColor { get; set; } = string.Empty;
    public string BackgroundColor { get; set; } = string.Empty;
    public string SurfaceColor { get; set; } = string.Empty;
    public string ErrorColor { get; set; } = string.Empty;
    public string WarningColor { get; set; } = string.Empty;
    public string SuccessColor { get; set; } = string.Empty;
    public string InfoColor { get; set; } = string.Empty;

    public string DarkPrimaryColor { get; set; } = string.Empty;
    public string DarkSecondaryColor { get; set; } = string.Empty;
    public string DarkTertiaryColor { get; set; } = string.Empty;
    public string DarkBackgroundColor { get; set; } = string.Empty;
    public string DarkSurfaceColor { get; set; } = string.Empty;
    public string DarkErrorColor { get; set; } = string.Empty;
    public string DarkWarningColor { get; set; } = string.Empty;
    public string DarkSuccessColor { get; set; } = string.Empty;
    public string DarkInfoColor { get; set; } = string.Empty;

    public string? LogoUrl { get; set; }
    public string? LogoDarkUrl { get; set; }
    public string? FaviconUrl { get; set; }
    public string FontFamily { get; set; } = string.Empty;
    public string HeadingFontFamily { get; set; } = string.Empty;
    public double FontSizeBase { get; set; }
    public double LineHeightBase { get; set; }
    public string BorderRadius { get; set; } = string.Empty;
    public int DefaultElevation { get; set; }
    public bool IsDefault { get; set; }

    public DateTimeOffset CreatedOnUtc { get; private set; }
    public string? CreatedBy { get; private set; }
    public DateTimeOffset? LastModifiedOnUtc { get; private set; }
    public string? LastModifiedBy { get; private set; }

    public static TenantTheme Create(string tenantId, string? createdBy = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return new TenantTheme
        {
            TenantId = tenantId,
            Id = Guid.NewGuid(),
            CreatedBy = createdBy,
            CreatedOnUtc = DateTimeOffset.UtcNow
        };
    }

    public void Update(string? modifiedBy)
    {
        LastModifiedBy = modifiedBy;
        LastModifiedOnUtc = DateTimeOffset.UtcNow;
    }

    public void ResetToDefaults()
    {
        PrimaryColor = "#2563EB";
        SecondaryColor = "#0F172A";
        TertiaryColor = "#6366F1";
        BackgroundColor = "#F8FAFC";
        SurfaceColor = "#FFFFFF";
        ErrorColor = "#DC2626";
        WarningColor = "#F59E0B";
        SuccessColor = "#16A34A";
        InfoColor = "#0284C7";

        DarkPrimaryColor = "#38BDF8";
        DarkSecondaryColor = "#94A3B8";
        DarkTertiaryColor = "#818CF8";
        DarkBackgroundColor = "#0B1220";
        DarkSurfaceColor = "#111827";
        DarkErrorColor = "#F87171";
        DarkWarningColor = "#FBBF24";
        DarkSuccessColor = "#22C55E";
        DarkInfoColor = "#38BDF8";

        LogoUrl = LogoDarkUrl = FaviconUrl = null;
        FontFamily = HeadingFontFamily = "Inter, sans-serif";
        FontSizeBase = 14;
        LineHeightBase = 1.5;
        BorderRadius = "4px";
        DefaultElevation = 1;
    }
}
