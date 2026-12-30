using GhaylStack.Modules.Identity.Contracts.Authorization;
using GhaylStack.Modules.Identity.Features.v1.Permissions.GetPermissionCatalog;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace GhaylStack.Modules.Identity.Tests.Authorization;

public sealed class V1PermissionLabelTests
{
    [Fact]
    public void PreservesThePublishedIdentityCatalog()
    {
        // Public fields recorded at 8ba1565. Permission order is tested separately.
        var rows = IdentityPermissions.All.OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => string.Join('\t', p.Name, V1PermissionLabels.Resolve(p.Name, p.Description),
                p.Resource, p.Action, p.IsBasic ? "1" : "0", p.IsRoot ? "1" : "0"));
        var bytes = Encoding.UTF8.GetBytes(string.Join('\n', rows));
        Assert.Equal("F25823C98C516569ED642366E23A4309E2A6CB1DE6419B5D5D84625C204A62E2",
            Convert.ToHexString(SHA256.HashData(bytes)));
    }

    [Theory]
    [InlineData("Permissions.Users.View", "قراءة المستخدمين")]
    [InlineData("Permissions.users.View", "View user accounts")]
    [InlineData("Permissions.Custom.View", "View user accounts")]
    public void LeavesExtensionsAndOverridesUntouched(string name, string label) =>
        Assert.Equal(label, V1PermissionLabels.Resolve(name, label));
}
