using System.ComponentModel.DataAnnotations;
using GhaylStack.Framework.Web.Observability.OpenTelemetry;

namespace Framework.Tests.Acceptance;

public sealed class ExporterAddressContractTests
{
    [Fact]
    public void Endpoint_exposes_the_public_optional_url_contract()
    {
        var settings = typeof(OpenTelemetryOptions.OtlpOptions);
        var property = settings.GetProperty(nameof(OpenTelemetryOptions.OtlpOptions.Endpoint));
        Assert.NotNull(property);
        var metadata = Assert.Single(property.GetCustomAttributes(typeof(UrlAttribute), inherit: false));
        Assert.IsType<UrlAttribute>(metadata);
        Assert.Empty(property.GetCustomAttributes(typeof(RequiredAttribute), inherit: false));
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("https://telemetry.example.invalid/v1/traces", true)]
    [InlineData("http://127.0.0.1:4318", true)]
    [InlineData("collector", false)]
    [InlineData("/v1/traces", false)]
    [InlineData("", false)]
    public void Direct_validation_preserves_optional_address_semantics(string? endpoint, bool accepted)
    {
        var options = new OpenTelemetryOptions.OtlpOptions { Endpoint = endpoint };
        var problems = new List<ValidationResult>();
        var result = Validator.TryValidateObject(options, new ValidationContext(options), problems, validateAllProperties: true);

        Assert.Equal(accepted, result);
        if (accepted)
        {
            Assert.Empty(problems);
        }
        else
        {
            var issue = Assert.Single(problems);
            Assert.Equal(nameof(options.Endpoint), Assert.Single(issue.MemberNames));
        }

        Assert.Equal(endpoint, options.Endpoint);
    }
}
