using GhaylStack.Framework.Core.Domain;

namespace GhaylStack.Modules.Multitenancy.Domain;

public class TenantTheme : BaseEntity<Guid>, IHasTenant, IAuditableEntity
{
    // Value types keep the palettes and branding local to this row. The public
    // scalar properties remain independently writable during materialization.
    private (Palette Day, Palette Night, Style Common) _appearance;

    private TenantTheme()
    {
        ResetToDefaults();
    }

    public string TenantId { get; private set; } = string.Empty;
    public bool IsDefault { get; set; }
    public string? CreatedBy { get; private set; }
    public DateTimeOffset CreatedOnUtc { get; private set; }
    public string? LastModifiedBy { get; private set; }
    public DateTimeOffset? LastModifiedOnUtc { get; private set; }

    public static TenantTheme Create(string tenantId, string? createdBy = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);

        return new TenantTheme
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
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
        _appearance = (
            Day: new Palette(
                Background: "#F8FAFC",
                Surface: "#FFFFFF",
                Primary: "#2563EB",
                Secondary: "#0F172A",
                Tertiary: "#6366F1",
                Info: "#0284C7",
                Success: "#16A34A",
                Warning: "#F59E0B",
                Error: "#DC2626"),
            Night: new Palette(
                Background: "#0B1220",
                Surface: "#111827",
                Primary: "#38BDF8",
                Secondary: "#94A3B8",
                Tertiary: "#818CF8",
                Info: "#38BDF8",
                Success: "#22C55E",
                Warning: "#FBBF24",
                Error: "#F87171"),
            Common: new Style(
                BorderRadius: "4px",
                DefaultElevation: 1,
                FontFamily: "Inter, sans-serif",
                HeadingFontFamily: "Inter, sans-serif",
                FontSizeBase: 14,
                LineHeightBase: 1.5,
                LogoUrl: null,
                LogoDarkUrl: null,
                FaviconUrl: null));
    }

    public string BackgroundColor
    {
        get => _appearance.Day.Background;
        set => _appearance.Day.Background = value;
    }

    public string DarkBackgroundColor
    {
        get => _appearance.Night.Background;
        set => _appearance.Night.Background = value;
    }

    public string SurfaceColor
    {
        get => _appearance.Day.Surface;
        set => _appearance.Day.Surface = value;
    }

    public string DarkSurfaceColor
    {
        get => _appearance.Night.Surface;
        set => _appearance.Night.Surface = value;
    }

    public string PrimaryColor
    {
        get => _appearance.Day.Primary;
        set => _appearance.Day.Primary = value;
    }

    public string DarkPrimaryColor
    {
        get => _appearance.Night.Primary;
        set => _appearance.Night.Primary = value;
    }

    public string SecondaryColor
    {
        get => _appearance.Day.Secondary;
        set => _appearance.Day.Secondary = value;
    }

    public string DarkSecondaryColor
    {
        get => _appearance.Night.Secondary;
        set => _appearance.Night.Secondary = value;
    }

    public string TertiaryColor
    {
        get => _appearance.Day.Tertiary;
        set => _appearance.Day.Tertiary = value;
    }

    public string DarkTertiaryColor
    {
        get => _appearance.Night.Tertiary;
        set => _appearance.Night.Tertiary = value;
    }

    public string InfoColor
    {
        get => _appearance.Day.Info;
        set => _appearance.Day.Info = value;
    }

    public string DarkInfoColor
    {
        get => _appearance.Night.Info;
        set => _appearance.Night.Info = value;
    }

    public string SuccessColor
    {
        get => _appearance.Day.Success;
        set => _appearance.Day.Success = value;
    }

    public string DarkSuccessColor
    {
        get => _appearance.Night.Success;
        set => _appearance.Night.Success = value;
    }

    public string WarningColor
    {
        get => _appearance.Day.Warning;
        set => _appearance.Day.Warning = value;
    }

    public string DarkWarningColor
    {
        get => _appearance.Night.Warning;
        set => _appearance.Night.Warning = value;
    }

    public string ErrorColor
    {
        get => _appearance.Day.Error;
        set => _appearance.Day.Error = value;
    }

    public string DarkErrorColor
    {
        get => _appearance.Night.Error;
        set => _appearance.Night.Error = value;
    }

    public string BorderRadius
    {
        get => _appearance.Common.BorderRadius;
        set => _appearance.Common.BorderRadius = value;
    }

    public int DefaultElevation
    {
        get => _appearance.Common.DefaultElevation;
        set => _appearance.Common.DefaultElevation = value;
    }

    public string FontFamily
    {
        get => _appearance.Common.FontFamily;
        set => _appearance.Common.FontFamily = value;
    }

    public string HeadingFontFamily
    {
        get => _appearance.Common.HeadingFontFamily;
        set => _appearance.Common.HeadingFontFamily = value;
    }

    public double FontSizeBase
    {
        get => _appearance.Common.FontSizeBase;
        set => _appearance.Common.FontSizeBase = value;
    }

    public double LineHeightBase
    {
        get => _appearance.Common.LineHeightBase;
        set => _appearance.Common.LineHeightBase = value;
    }

    public string? LogoUrl
    {
        get => _appearance.Common.LogoUrl;
        set => _appearance.Common.LogoUrl = value;
    }

    public string? LogoDarkUrl
    {
        get => _appearance.Common.LogoDarkUrl;
        set => _appearance.Common.LogoDarkUrl = value;
    }

    public string? FaviconUrl
    {
        get => _appearance.Common.FaviconUrl;
        set => _appearance.Common.FaviconUrl = value;
    }

    private record struct Palette(
        string Background,
        string Surface,
        string Primary,
        string Secondary,
        string Tertiary,
        string Info,
        string Success,
        string Warning,
        string Error);

    private record struct Style(
        string BorderRadius,
        int DefaultElevation,
        string FontFamily,
        string HeadingFontFamily,
        double FontSizeBase,
        double LineHeightBase,
        string? LogoUrl,
        string? LogoDarkUrl,
        string? FaviconUrl);
}
