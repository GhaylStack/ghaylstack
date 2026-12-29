using System.Text.Json;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.UpdateTenantTheme;
using GhaylStack.Modules.Multitenancy.Features.v1.UpdateTenantTheme;
using Multitenancy.Tests.Support;

namespace Multitenancy.Tests.Validators;

public sealed class ThemeBoundaryTests
{
    private readonly UpdateTenantThemeCommandValidator _validator =
        new(MultitenancyResourcesLocalizerFactory.Create());

    [Fact]
    public void NullAssetsAreAValidationFailureButOmissionRetainsTheDefault()
    {
        var normal = new UpdateTenantThemeCommand(TenantThemeDto.Default);
        _validator.Validate(normal).IsValid.ShouldBeTrue();
        var missing = new UpdateTenantThemeCommand(TenantThemeDto.Default with { BrandAssets = null! });
        _validator.Validate(missing).Errors.ShouldContain(error => error.PropertyName == "Theme.BrandAssets");
    }

    [Theory]
    [InlineData("LightPalette")]
    [InlineData("DarkPalette")]
    public void EveryColorRejectsExtraLineBreaksWithoutRejectingAlphaChannels(string palette)
    {
        string[] fields = ["Primary", "Secondary", "Tertiary", "Background", "Surface", "Error", "Warning", "Success", "Info"];
        foreach (var field in fields)
        {
            var json = JsonSerializer.SerializeToNode(TenantThemeDto.Default)!.AsObject();
            json[palette]![field] = "#aF009911";
            var accepted = new UpdateTenantThemeCommand(json.Deserialize<TenantThemeDto>()!);
            _validator.Validate(accepted).IsValid.ShouldBeTrue();

            foreach (string invalid in new[] { "#FA0000\n", "#CC00FF\r\n", "#11223344\n", "#334455 " })
            {
                json[palette]![field] = invalid;
                var rejected = new UpdateTenantThemeCommand(json.Deserialize<TenantThemeDto>()!);
                var errors = _validator.Validate(rejected).Errors;
                errors.ShouldContain(error => error.PropertyName == $"Theme.{palette}.{field}");
            }
        }
    }

    [Theory]
    [InlineData("4px\n")]
    [InlineData("4px\r\n")]
    [InlineData("2rem\n")]
    public void RadiusRejectsTerminalControls(string radius)
    {
        var theme = TenantThemeDto.Default with { Layout = new LayoutDto { BorderRadius = radius } };
        _validator.Validate(new UpdateTenantThemeCommand(theme)).Errors
            .ShouldContain(error => error.PropertyName == "Theme.Layout.BorderRadius");
    }
}
