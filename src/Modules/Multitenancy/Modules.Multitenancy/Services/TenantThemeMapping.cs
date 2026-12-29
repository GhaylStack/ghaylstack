using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Domain;

namespace GhaylStack.Modules.Multitenancy.Services;

internal static class TenantThemeMapping
{
    public static TenantThemeDto Read(TenantTheme? source)
    {
        if (source is null)
        {
            return TenantThemeDto.Default;
        }

        return new TenantThemeDto
        {
            HasStoredTheme = true,
            IsDefault = source.IsDefault,
            LightPalette = new PaletteDto
            {
                Primary = source.PrimaryColor,
                Secondary = source.SecondaryColor,
                Tertiary = source.TertiaryColor,
                Background = source.BackgroundColor,
                Surface = source.SurfaceColor,
                Error = source.ErrorColor,
                Info = source.InfoColor,
                Success = source.SuccessColor,
                Warning = source.WarningColor
            },
            DarkPalette = new PaletteDto
            {
                Primary = source.DarkPrimaryColor,
                Secondary = source.DarkSecondaryColor,
                Tertiary = source.DarkTertiaryColor,
                Background = source.DarkBackgroundColor,
                Surface = source.DarkSurfaceColor,
                Error = source.DarkErrorColor,
                Info = source.DarkInfoColor,
                Success = source.DarkSuccessColor,
                Warning = source.DarkWarningColor
            },
            Typography = new TypographyDto
            {
                FontFamily = source.FontFamily,
                HeadingFontFamily = source.HeadingFontFamily,
                FontSizeBase = source.FontSizeBase,
                LineHeightBase = source.LineHeightBase
            },
            Layout = new LayoutDto
            {
                BorderRadius = source.BorderRadius,
                DefaultElevation = source.DefaultElevation
            },
            BrandAssets = new BrandAssetsDto
            {
                LogoUrl = source.LogoUrl,
                LogoDarkUrl = source.LogoDarkUrl,
                FaviconUrl = source.FaviconUrl
            }
        };
    }

    public static void ApplyStyle(TenantThemeDto source, TenantTheme target)
    {
        var light = source.LightPalette;
        target.PrimaryColor = light.Primary;
        target.SecondaryColor = light.Secondary;
        target.TertiaryColor = light.Tertiary;
        target.BackgroundColor = light.Background;
        target.SurfaceColor = light.Surface;
        target.ErrorColor = light.Error;
        target.InfoColor = light.Info;
        target.SuccessColor = light.Success;
        target.WarningColor = light.Warning;

        var dark = source.DarkPalette;
        target.DarkPrimaryColor = dark.Primary;
        target.DarkSecondaryColor = dark.Secondary;
        target.DarkTertiaryColor = dark.Tertiary;
        target.DarkBackgroundColor = dark.Background;
        target.DarkSurfaceColor = dark.Surface;
        target.DarkErrorColor = dark.Error;
        target.DarkInfoColor = dark.Info;
        target.DarkSuccessColor = dark.Success;
        target.DarkWarningColor = dark.Warning;

        target.FontFamily = source.Typography.FontFamily;
        target.HeadingFontFamily = source.Typography.HeadingFontFamily;
        target.FontSizeBase = source.Typography.FontSizeBase;
        target.LineHeightBase = source.Typography.LineHeightBase;
        target.BorderRadius = source.Layout.BorderRadius;
        target.DefaultElevation = source.Layout.DefaultElevation;
    }
}
