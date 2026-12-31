using System;
using System.Linq;
using System.Linq.Expressions;
using FluentValidation;
using GhaylStack.Framework.Storage;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.UpdateTenantTheme;
using GhaylStack.Modules.Multitenancy.Localization;
using Microsoft.Extensions.Localization;

namespace GhaylStack.Modules.Multitenancy.Features.v1.UpdateTenantTheme;

public class UpdateTenantThemeCommandValidator : AbstractValidator<UpdateTenantThemeCommand>
{
    public UpdateTenantThemeCommandValidator(IStringLocalizer<MultitenancyResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);

        var palette = PaletteRules(localizer);
        var theme = Section<TenantThemeDto>();
        theme.RuleFor(x => x.LightPalette).NotNull().SetValidator(palette);
        theme.RuleFor(x => x.DarkPalette).NotNull().SetValidator(palette);
        theme.RuleFor(x => x.Typography).NotNull().SetValidator(TypographyRules(localizer));
        theme.RuleFor(x => x.Layout).NotNull().SetValidator(LayoutRules(localizer));
        theme.RuleFor(x => x.BrandAssets).NotNull().SetValidator(AssetRules(localizer));

        RuleFor(x => x.Theme)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage(_ => localizer["Validation.ThemeRequired"].Value)
            .SetValidator(theme);
    }

    private static InlineValidator<T> Section<T>() => new()
    {
        ClassLevelCascadeMode = CascadeMode.Continue,
        RuleLevelCascadeMode = CascadeMode.Stop
    };

    private static InlineValidator<PaletteDto> PaletteRules(IStringLocalizer<MultitenancyResources> localizer)
    {
        var rules = Section<PaletteDto>();
        Color(x => x.Primary);
        Color(x => x.Secondary);
        Color(x => x.Tertiary);
        Color(x => x.Background);
        Color(x => x.Surface);
        Color(x => x.Error);
        Color(x => x.Warning);
        Color(x => x.Success);
        Color(x => x.Info);
        return rules;

        void Color(Expression<Func<PaletteDto, string>> property)
        {
            var name = Leaf(property);
            rules.RuleFor(property)
                .NotEmpty()
                .Must(IsHexColor).WithMessage(_ => localizer["Validation.ColorMustBeHex", name].Value);
        }
    }

    private static bool IsHexColor(string value)
    {
        if (value.Length is not (7 or 9) || value[0] != '#')
        {
            return false;
        }

        foreach (var digit in value.AsSpan(1))
        {
            if (!char.IsAsciiHexDigit(digit))
            {
                return false;
            }
        }

        return true;
    }

    private static InlineValidator<TypographyDto> TypographyRules(IStringLocalizer<MultitenancyResources> localizer)
    {
        var rules = Section<TypographyDto>();
        Font(x => x.FontFamily);
        Font(x => x.HeadingFontFamily);
        rules.RuleFor(x => x.FontSizeBase)
            .InclusiveBetween(10d, 24d).WithMessage(_ => localizer["Validation.FontSizeBaseRange"].Value);
        rules.RuleFor(x => x.LineHeightBase)
            .InclusiveBetween(1d, 2.5d).WithMessage(_ => localizer["Validation.LineHeightBaseRange"].Value);
        return rules;

        void Font(Expression<Func<TypographyDto, string>> property)
        {
            var name = Leaf(property);
            rules.RuleFor(property)
                .NotEmpty()
                .MaximumLength(200)
                .Must(value => TypographyDto.WebSafeFonts.Contains(value, StringComparer.Ordinal))
                .WithMessage(_ => localizer["Validation.FontFamilyWebSafe", name].Value);
        }
    }

    private static InlineValidator<LayoutDto> LayoutRules(IStringLocalizer<MultitenancyResources> localizer)
    {
        var rules = Section<LayoutDto>();
        rules.RuleFor(x => x.BorderRadius)
            .NotEmpty()
            .MaximumLength(20)
            .Must(IsRadius).WithMessage(_ => localizer["Validation.BorderRadiusInvalid"].Value);
        rules.RuleFor(x => x.DefaultElevation)
            .InclusiveBetween(0, 24).WithMessage(_ => localizer["Validation.DefaultElevationRange"].Value);
        return rules;
    }

    private static bool IsRadius(string value)
    {
        var offset = 0;
        while (offset < value.Length && char.IsDigit(value[offset]))
        {
            offset++;
        }

        return offset > 0 && value.AsSpan(offset) is "px" or "rem" or "em" or "%";
    }

    private static InlineValidator<BrandAssetsDto> AssetRules(IStringLocalizer<MultitenancyResources> localizer)
    {
        var rules = Section<BrandAssetsDto>();
        Asset(x => x.LogoUrl);
        Asset(x => x.LogoDarkUrl);
        Asset(x => x.FaviconUrl);
        return rules;

        void Asset(Expression<Func<BrandAssetsDto, string?>> property)
        {
            var name = Leaf(property);
            rules.RuleFor(property)
                .Must(IsAssetUrl).WithMessage(_ => localizer["Validation.BrandAssetUrlInvalid", name].Value);
        }
    }

    private static bool IsAssetUrl(string? value) =>
        string.IsNullOrEmpty(value)
        || value.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)
        || (!string.IsNullOrWhiteSpace(value) && ClientImageUrl.IsValid(value));

    // Explicit member selections give the resource its original, unformatted leaf name.
    private static string Leaf<T, TValue>(Expression<Func<T, TValue>> property) =>
        ((MemberExpression)property.Body).Member.Name;
}
