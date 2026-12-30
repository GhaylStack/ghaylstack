using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Services;
using NSubstitute;

namespace Files.Tests.Services;

public class FileAccessPolicyRegistryTests
{
    [Fact]
    public void Resolve_Should_ReturnPolicy_When_Registered()
    {
        var p = Substitute.For<IFileAccessPolicy>();
        p.OwnerType.Returns("Product");
        var reg = new FileAccessPolicyRegistry([p]);
        reg.Resolve("Product").ShouldBe(p);
    }

    [Fact]
    public void Resolve_Should_BeCaseInsensitive()
    {
        var p = Substitute.For<IFileAccessPolicy>();
        p.OwnerType.Returns("MyFiles");
        var reg = new FileAccessPolicyRegistry([p]);
        reg.Resolve("MYFILES").ShouldBe(p);
    }

    [Fact]
    public void Resolve_Should_ReturnNull_When_NotRegistered()
    {
        var reg = new FileAccessPolicyRegistry([]);
        reg.Resolve("Unknown").ShouldBeNull();
    }

    [Fact]
    public void Resolve_Should_TakeLastWinsOnDuplicateOwnerType()
    {
        var first = new OwnerPolicy(false);
        var second = new OwnerPolicy(false);

        var reg = new FileAccessPolicyRegistry([first, second]);
        reg.Resolve("Product").ShouldBe(second);
    }

    [Fact]
    public void A_later_registration_cannot_relax_private_storage()
    {
        var restricted = new OwnerPolicy(true);
        var registry = new FileAccessPolicyRegistry([new OwnerPolicy(false), restricted, new OwnerPolicy(false)]);
        registry.Resolve("product").ShouldBeSameAs(restricted);
        registry.ForGenericListing("Product").ShouldBeNull();
        registry.GetPrivateOwners().ShouldBe(["Product"]);
    }

    private sealed class OwnerPolicy(bool requiresPrivate) : IFileAccessPolicy
    {
        public string OwnerType => "Product";
        public bool RequiresPrivateFiles => requiresPrivate;

        public Task<bool> CanAttachAsync(Guid? ownerId, string currentUserId, CancellationToken cancellationToken)
            => Task.FromResult(false);

        public Task<bool> CanReadAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
            => Task.FromResult(false);

        public Task<bool> CanDeleteAsync(FileAccessContext context, string currentUserId, CancellationToken cancellationToken)
            => Task.FromResult(false);
    }
}
