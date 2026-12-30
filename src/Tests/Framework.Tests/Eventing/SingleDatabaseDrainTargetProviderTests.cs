using GhaylStack.Framework.Eventing;
using Shouldly;
using Xunit;

namespace Framework.Tests.Eventing;

public class SingleDatabaseDrainTargetProviderTests
{
    [Fact]
    public async Task Returns_One_Default_Target()
    {
        var provider = new SingleDatabaseDrainTargetProvider();

        var targets = await provider.GetTargetsAsync(CancellationToken.None);

        targets.Count.ShouldBe(1);
        var target = targets.Single();
        target.TenantId.ShouldBeNull();
        target.ConnectionString.ShouldBeNull();
    }
}
