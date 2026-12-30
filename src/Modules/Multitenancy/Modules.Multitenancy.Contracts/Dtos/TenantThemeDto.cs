using GhaylStack.Framework.Shared.Storage;
using System.ComponentModel;

namespace GhaylStack.Modules.Multitenancy.Contracts.Dtos;

[ImmutableObject(true)]
public sealed record TenantThemeDto
{
    public static TenantThemeDto Default => new();

    public PaletteDto LightPalette { get; init; } = PaletteDto.DefaultLight;
    public PaletteDto DarkPalette { get; init; } = PaletteDto.DefaultDark;
    public BrandAssetsDto BrandAssets { get; init; } = new();
    public TypographyDto Typography { get; init; } = new();
    public LayoutDto Layout { get; init; } = new();

    // Storage supplies both flags, even for a tenant using the system colors.
    public bool HasStoredTheme { get; init; }
    public bool IsDefault { get; init; }
}

[ImmutableObject(true)]
public sealed record PaletteDto
{
    public static PaletteDto DefaultLight => new();
    public static PaletteDto DefaultDark => new(dark: true);

    // A partial palette in JSON always starts from the light values. Only an
    // omitted dark palette gets the complete dark set from TenantThemeDto.
    public PaletteDto() : this(dark: false)
    {
    }

    private PaletteDto(bool dark)
    {
        string Color(string lightValue, string darkValue) => dark ? darkValue : lightValue;

        Primary = Color("#2563EB", "#38BDF8");
        Secondary = Color("#0F172A", "#94A3B8");
        Tertiary = Color("#6366F1", "#818CF8");
        Background = Color("#F8FAFC", "#0B1220");
        Surface = Color("#FFFFFF", "#111827");
        Error = Color("#DC2626", "#F87171");
        Warning = Color("#F59E0B", "#FBBF24");
        Success = Color("#16A34A", "#22C55E");
        Info = Color("#0284C7", "#38BDF8");
    }

    public string Primary { get; init; }
    public string Secondary { get; init; }
    public string Tertiary { get; init; }
    public string Background { get; init; }
    public string Surface { get; init; }
    public string Error { get; init; }
    public string Warning { get; init; }
    public string Success { get; init; }
    public string Info { get; init; }
}

[ImmutableObject(true)]
public sealed record BrandAssetsDto
{
    public string? LogoUrl { get; init; }
    public FileUploadRequest? Logo { get; init; }
    public bool DeleteLogo { get; init; }

    public string? LogoDarkUrl { get; init; }
    public FileUploadRequest? LogoDark { get; init; }
    public bool DeleteLogoDark { get; init; }

    public string? FaviconUrl { get; init; }
    public FileUploadRequest? Favicon { get; init; }
    public bool DeleteFavicon { get; init; }
}

[ImmutableObject(true)]
public sealed record TypographyDto
{
    public static IReadOnlyList<string> WebSafeFonts { get; } =
    [
        "Inter, sans-serif",
        "Arial, sans-serif",
        "Helvetica, sans-serif",
        "Georgia, serif",
        "Times New Roman, serif",
        "Verdana, sans-serif",
        "Tahoma, sans-serif",
        "Trebuchet MS, sans-serif",
        "Courier New, monospace",
        "Lucida Console, monospace",
        "Segoe UI, sans-serif",
        "Roboto, sans-serif",
        "Open Sans, sans-serif",
        "system-ui, sans-serif"
    ];

    public string FontFamily { get; init; } = WebSafeFonts[0];
    public string HeadingFontFamily { get; init; } = WebSafeFonts[0];
    public double FontSizeBase { get; init; } = 14;
    public double LineHeightBase { get; init; } = 1.5;
}

[ImmutableObject(true)]
public sealed record LayoutDto
{
    public string BorderRadius { get; init; } = "4px";
    public int DefaultElevation { get; init; } = 1;
}
