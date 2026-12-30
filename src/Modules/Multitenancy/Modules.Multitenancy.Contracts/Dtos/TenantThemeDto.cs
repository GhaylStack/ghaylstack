using System.ComponentModel;
using GhaylStack.Framework.Shared.Storage;

namespace GhaylStack.Modules.Multitenancy.Contracts.Dtos;

// HybridCache shares the read model. Its mapper supplies URLs only, never mutable upload requests.
[ImmutableObject(true)]
public sealed record TenantThemeDto
{
    public static TenantThemeDto Default => new();

    public PaletteDto LightPalette { get; init; } = PaletteDto.DefaultLight;
    public PaletteDto DarkPalette { get; init; } = PaletteDto.DefaultDark;
    public BrandAssetsDto BrandAssets { get; init; } = new();
    public TypographyDto Typography { get; init; } = new();
    public LayoutDto Layout { get; init; } = new();
    public bool HasStoredTheme { get; init; }
    public bool IsDefault { get; init; }
}

[ImmutableObject(true)]
public sealed record PaletteDto
{
    public string Primary { get; init; } = "#2563EB";
    public string Secondary { get; init; } = "#0F172A";
    public string Tertiary { get; init; } = "#6366F1";
    public string Background { get; init; } = "#F8FAFC";
    public string Surface { get; init; } = "#FFFFFF";
    public string Error { get; init; } = "#DC2626";
    public string Warning { get; init; } = "#F59E0B";
    public string Success { get; init; } = "#16A34A";
    public string Info { get; init; } = "#0284C7";

    public static PaletteDto DefaultLight => new();

    public static PaletteDto DefaultDark => new()
    {
        Primary = "#38BDF8",
        Secondary = "#94A3B8",
        Tertiary = "#818CF8",
        Background = "#0B1220",
        Surface = "#111827",
        Error = "#F87171",
        Warning = "#FBBF24",
        Success = "#22C55E",
        Info = "#38BDF8"
    };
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
    private const string DefaultFont = "Inter, sans-serif";

    public string FontFamily { get; init; } = DefaultFont;
    public string HeadingFontFamily { get; init; } = DefaultFont;
    public double FontSizeBase { get; init; } = 14;
    public double LineHeightBase { get; init; } = 1.5;

    public static IReadOnlyList<string> WebSafeFonts { get; } = Array.AsReadOnly<string>(
    [
        DefaultFont,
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
    ]);
}

[ImmutableObject(true)]
public sealed record LayoutDto
{
    public string BorderRadius { get; init; } = "4px";
    public int DefaultElevation { get; init; } = 1;
}
