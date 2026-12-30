using GhaylStack.Framework.Shared.Multitenancy;
using Root = GhaylStack.Framework.Shared.Multitenancy.MultitenancyConstants.Root;

namespace Multitenancy.Tests;

public sealed class RootCatalogCreationTests
{
    [Fact]
    public void Initial_root_is_active_with_shared_storage_and_accepts_the_first_year()
    {
        var initial = new AppTenantInfo(Root.Id, Root.Name, null, Root.EmailAddress, Root.Issuer);
        var anniversary = DateTime.UtcNow.AddYears(1);
        initial.SetValidity(anniversary);

        initial.IsActive.ShouldBeTrue();
        initial.ValidUpto.ShouldBe(anniversary);
        initial.Identifier.ShouldBe(Root.Id);
        initial.ConnectionString.ShouldBe(string.Empty);
        initial.AdminEmail.ShouldBe(Root.EmailAddress);
        initial.Issuer.ShouldBe(Root.Issuer);
    }

    [Fact]
    public void Root_rejects_both_state_transitions_without_altering_its_subscription()
    {
        var root = new AppTenantInfo(Root.Id, Root.Name, null, Root.EmailAddress, Root.Issuer);
        var validity = root.ValidUpto;

        Should.Throw<InvalidOperationException>(root.Activate);
        Should.Throw<InvalidOperationException>(root.Deactivate);
        root.IsActive.ShouldBeTrue();
        root.ValidUpto.ShouldBe(validity);
    }
}
