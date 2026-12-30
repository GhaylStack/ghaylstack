using GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;
using Microsoft.Extensions.Configuration;

namespace Identity.Tests.Services;

public sealed class ClientAppHeaderTests
{
    private static IConfiguration Hints(string? alias, params string[] headers)
    {
        var values = new Dictionary<string, string?>
        {
            ["Identity:Compatibility:AppHintHeader"] = alias,
        };
        for (int index = 0; index < headers.Length; index++)
        {
            values[$"CorsOptions:AllowedHeaders:{index}"] = headers[index];
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    [Fact]
    public void Application_hint_transition_uses_only_declared_names()
    {
        const string current = GenerateTokenEndpoint.GhaylAppHeader;
        GenerateTokenEndpoint.CompatibilityHeader(null).ShouldBeNull();
        GenerateTokenEndpoint.CompatibilityHeader(Hints(null, current, "Authorization")).ShouldBeNull();
        GenerateTokenEndpoint.CompatibilityHeader(Hints(null, "X-Sample-App")).ShouldBeNull();
        GenerateTokenEndpoint.CompatibilityHeader(Hints(null, current, "X-Sample-App", "x-sample-app"))
            .ShouldBe("X-Sample-App");
        GenerateTokenEndpoint.CompatibilityHeader(Hints("X-Sample-App", current, "x-sample-app", "X-Another-App"))
            .ShouldBe("X-Sample-App");
        Should.Throw<InvalidOperationException>(() =>
            GenerateTokenEndpoint.CompatibilityHeader(Hints(null, current, "X-Sample-App", "X-Another-App")));
        Should.Throw<InvalidOperationException>(() =>
            GenerateTokenEndpoint.CompatibilityHeader(Hints("X-Another-App", current, "X-Sample-App")));
    }

    [Theory]
    [InlineData("Authorization")]
    [InlineData("")]
    [InlineData("X-Guest_App")]
    [InlineData("X--App")]
    [InlineData("X-Bad--Value-App")]
    [InlineData("X-Bad\r\nHeader-App")]
    [InlineData("X-GHAYL-app")]
    [InlineData("X-عميل-App")]
    public void Unsafe_or_duplicate_configuration_is_rejected_before_login(string value)
    {
        Should.Throw<InvalidOperationException>(() => GenerateTokenEndpoint.CompatibilityHeader(Hints(value)));
    }

    [Theory]
    [InlineData("admin", "dashboard", true)]
    [InlineData("dashboard", "admin", true)]
    [InlineData("ADMIN", "admin", false)]
    [InlineData(" dashboard ", "dashboard", false)]
    [InlineData(null, "dashboard", false)]
    [InlineData("admin", null, false)]
    [InlineData("", "dashboard", false)]
    [InlineData(null, null, false)]
    [InlineData("dashboard,admin", null, true)]
    [InlineData(null, "admin,dashboard", true)]
    public void ConflictingHeaderValues_AreDetected(string? modern, string? legacy, bool conflict)
    {
        GenerateTokenEndpoint.HasAmbiguousApp(modern, legacy).ShouldBe(conflict);
    }

    [Theory]
    [InlineData("root", "dashboard", true)]
    [InlineData("ROOT", "DASHBOARD", true)]
    [InlineData("root", " dashboard ", true)]
    [InlineData(" root ", "dashboard", true)]
    [InlineData("root", "admin", false)]
    [InlineData("acme", "dashboard", false)]
    public void RootDashboardBoundary_IsPreserved(string tenant, string app, bool denied)
    {
        GenerateTokenEndpoint.IsRootViaDashboard(tenant, app).ShouldBe(denied);
    }
}
