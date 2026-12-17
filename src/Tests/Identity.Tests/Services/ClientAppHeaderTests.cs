using GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;

namespace Identity.Tests.Services;

public sealed class ClientAppHeaderTests
{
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
