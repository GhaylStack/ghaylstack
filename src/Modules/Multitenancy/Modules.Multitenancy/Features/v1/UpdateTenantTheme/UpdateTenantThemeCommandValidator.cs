using System.Buffers;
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
    private static readonly SearchValues<char> HexDigits = SearchValues.Create("0123456789abcdefABCDEF");

    public UpdateTenantThemeCommandValidator(IStringLocalizer<MultitenancyResources> localizer)
    {
        ArgumentNullException.ThrowIfNull(localizer);
        var palette = PaletteRules(localizer);

        RuleFor(command => command.Theme)
            .Cascade(CascadeMode.Stop)
            .NotNull().WithMessage(_ => localizer["Validation.ThemeRequired"])
            .ChildRules(theme =>
            {
                theme.RuleFor(t => t.LightPalette).NotNull().SetValidator(palette);
                theme.RuleFor(t => t.DarkPalette).NotNull().SetValidator(palette);
                theme.RuleFor(t => t.Typography).NotNull().SetValidator(TypographyRules(localizer));
                theme.RuleFor(t => t.Layout).NotNull().SetValidator(LayoutRules(localizer));
                theme.RuleFor(t => t.BrandAssets).NotNull().SetValidator(AssetRules(localizer));
            });
    }

    private static InlineValidator<PaletteDto> PaletteRules(IStringLocalizer<MultitenancyResources> localizer)
    {
        var rules = new InlineValidator<PaletteDto>();
        Color(p => p.Primary);
        Color(p => p.Secondary);
        Color(p => p.Tertiary);
        Color(p => p.Background);
        Color(p => p.Surface);
        Color(p => p.Error);
        Color(p => p.Warning);
        Color(p => p.Success);
        Color(p => p.Info);
        return rules;

        void Color(Expression<Func<PaletteDto, string>> field)
        {
            var name = ((MemberExpression)field.Body).Member.Name;
            rules.RuleFor(field).Cascade(CascadeMode.Stop).NotEmpty()
                .Must(IsColor).WithMessage(_ => localizer["Validation.ColorMustBeHex", name]);
        }
    }

    private static bool IsColor(string? value)
        => value is { Length: 7 or 9 } && value[0] == '#' &&
           !value.AsSpan(1).ContainsAnyExcept(HexDigits);

    private static InlineValidator<TypographyDto> TypographyRules(IStringLocalizer<MultitenancyResources> localizer)
    {
        var rules = new InlineValidator<TypographyDto>();
        Font(t => t.FontFamily);
        Font(t => t.HeadingFontFamily);
        rules.RuleFor(t => t.FontSizeBase).InclusiveBetween(10d, 24d)
            .WithMessage(_ => localizer["Validation.FontSizeBaseRange"]);
        rules.RuleFor(t => t.LineHeightBase).InclusiveBetween(1d, 2.5d)
            .WithMessage(_ => localizer["Validation.LineHeightBaseRange"]);
        return rules;

        void Font(Expression<Func<TypographyDto, string>> field)
        {
            var name = ((MemberExpression)field.Body).Member.Name;
            rules.RuleFor(field).Cascade(CascadeMode.Stop).NotEmpty().MaximumLength(200)
                .Must(static font => TypographyDto.WebSafeFonts.Contains(font, StringComparer.Ordinal))
                .WithMessage(_ => localizer["Validation.FontFamilyWebSafe", name]);
        }
    }

    private static InlineValidator<LayoutDto> LayoutRules(IStringLocalizer<MultitenancyResources> localizer)
    {
        var rules = new InlineValidator<LayoutDto>();
        rules.RuleFor(layout => layout.BorderRadius).Cascade(CascadeMode.Stop)
            .NotEmpty().MaximumLength(20).Must(IsRadius)
            .WithMessage(_ => localizer["Validation.BorderRadiusInvalid"]);
        rules.RuleFor(layout => layout.DefaultElevation).InclusiveBetween(0, 24)
            .WithMessage(_ => localizer["Validation.DefaultElevationRange"]);
        return rules;
    }

    private static bool IsRadius(string value)
    {
        // Decimal digits are intentionally Unicode-aware. The complete suffix
        // must be a supported unit, with no trailing spaces or line breaks.
        var position = 0;
        while (position < value.Length && char.IsDigit(value[position]))
        {
            position++;
        }

        return position > 0 && value.AsSpan(position) is "px" or "rem" or "em" or "%";
    }

    private static InlineValidator<BrandAssetsDto> AssetRules(IStringLocalizer<MultitenancyResources> localizer)
    {
        var rules = new InlineValidator<BrandAssetsDto>();
        Asset(a => a.LogoUrl);
        Asset(a => a.LogoDarkUrl);
        Asset(a => a.FaviconUrl);
        return rules;

        void Asset(Expression<Func<BrandAssetsDto, string?>> field)
        {
            var name = ((MemberExpression)field.Body).Member.Name;
            rules.RuleFor(field).Must(static url => string.IsNullOrEmpty(url)
                    || url.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase)
                    || ClientImageUrl.IsValid(url))
                .WithMessage(_ => localizer["Validation.BrandAssetUrlInvalid", name]);
        }
    }
}
