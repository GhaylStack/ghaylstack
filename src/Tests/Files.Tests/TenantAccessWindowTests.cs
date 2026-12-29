using GhaylStack.Framework.Shared.Multitenancy;
using Xunit;

namespace Files.Tests;

public sealed class TenantAccessWindowTests
{
    private static readonly DateTime Boundary = new(2031, 3, 22, 23, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(7)]
    public void DeadlineUsesTheSameInclusiveUtcBoundaryAsAdmission(int days)
    {
        var policy = new TenantAccessWindow(days);
        var tenant = new AppTenantInfo("subscriber", "subscriber")
        {
            IsActive = true, ValidUpto = DateTime.SpecifyKind(Boundary, DateTimeKind.Unspecified)
        };
        var last = Boundary.AddDays(Math.Max(0, days));
        var deadline = policy.TicketDeadline(tenant);
        Assert.Equal(new DateTimeOffset(last.AddTicks(1)), deadline);
        Assert.True(policy.Allows(tenant, last));
        Assert.False(policy.Allows(tenant, last.AddTicks(1)));
        tenant.IsActive = false;
        Assert.False(policy.Allows(tenant, Boundary.AddDays(-1)));
    }

    [Fact]
    public void OnlyActiveRootMayBypassExpiry()
    {
        var policy = new TenantAccessWindow(1);
        var root = new AppTenantInfo(MultitenancyConstants.Root.Id, "operator") { IsActive = true };
        Assert.True(policy.Allows(root, Boundary));
        Assert.Equal(DateTimeOffset.MaxValue, policy.TicketDeadline(root));
        root.IsActive = false;
        Assert.False(policy.Allows(root, Boundary));
        Assert.False(policy.Allows(new AppTenantInfo("ROOT", "operator") { IsActive = true }, Boundary));
        Assert.False(policy.Allows(new AppTenantInfo("", "missing") { IsActive = true, ValidUpto = Boundary }, Boundary));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(int.MaxValue)]
    public void SaturatesBeforeTimeArithmeticCanOverflow(int days)
    {
        var policy = new TenantAccessWindow(days);
        var tenant = new AppTenantInfo("a", "a") { IsActive = true, ValidUpto = DateTime.MaxValue };
        Assert.Equal(DateTimeOffset.MaxValue, policy.TicketDeadline(tenant));
        Assert.True(policy.Allows(tenant, DateTime.MaxValue));
        Assert.Equal(DateTimeKind.Utc, TenantAccessWindow.LastValidInstant(tenant.ValidUpto, days).Kind);
        Assert.Equal(DateTime.MaxValue, TenantAccessWindow.LastValidInstant(Boundary, int.MaxValue));
    }
}
