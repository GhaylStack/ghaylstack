using Integration.Middleware.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Integration.Middleware.Tests.Tests;

[Collection(MiddlewareCollectionDefinition.Name)]
public sealed class FixtureOwnershipTests(MiddlewareWebApplicationFactory factory)
{
    [Fact]
    public void DatabaseGuardRejectsMissingAndReconfiguredTargets()
    {
        var services = factory.Services;
        var owns = services.GetRequiredKeyedService<Func<string?, bool>>("FreshInstallationDatabase");
        var active = services.GetRequiredService<IConfiguration>()["DatabaseOptions:ConnectionString"];

        string.IsNullOrWhiteSpace(active).ShouldBeFalse();
        owns(active).ShouldBeTrue();
        owns(null).ShouldBeFalse();
        owns(string.Empty).ShouldBeFalse();
        owns("Host=localhost").ShouldBeFalse();
        owns(string.Concat(active, ";Database=other")).ShouldBeFalse();
    }
}
