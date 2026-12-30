using GhaylStack.Framework.Core;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Framework.Storage;
using Xunit;

namespace Identity.Tests;

public sealed class StoredNameTests
{
    [Fact]
    public void NewIdentityRecordsUseCanonicalStoredNames()
    {
        Assert.Equal("GhaylUser", StoredNameAttribute.For(typeof(GhaylUser)));
        Assert.Equal("GhaylRole", StoredNameAttribute.For(typeof(GhaylRole)));
        Assert.Equal("GhaylRoleClaim", StoredNameAttribute.For(typeof(GhaylRoleClaim)));
        Assert.Equal("ghayluser", StorageUploadKeys.FolderFor<GhaylUser>());
        Assert.Equal(nameof(StoredNameTests), StoredNameAttribute.For(typeof(StoredNameTests)));
    }
}
