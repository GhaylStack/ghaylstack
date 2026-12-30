using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Events;
using Identity.Tests.Support;
using Microsoft.EntityFrameworkCore;

namespace Identity.Tests.Events;

public sealed class AvatarRelocationTests
{
    private static readonly Guid User = Guid.Parse("ab215109-ed57-49db-806c-9ec8704b1c21");
    private static readonly Guid FileId = Guid.Parse("f80d9e3e-bcf0-4a64-9ab1-74aa6906ca78");
    private const string Key = "tenants/acme/user/2025/01/f80d9e3ebcf04a649ab174aa6906ca78/avatar.png";
    private const string Published = "https://static.example.invalid/assets/public/" + Key;
    private const string BucketLink = "http://storage.invalid:9000/uploads/" + Key;

    private static FileStorageKeyChangedIntegrationEvent Move() =>
        new(Guid.NewGuid(), DateTime.UtcNow, "acme", "migration", "Files", FileId, "User", User,
            Key, "public/" + Key, Visibility.Public, Published);

    [Theory]
    [InlineData(BucketLink)]
    [InlineData("https://storage.invalid/" + Key)]
    public async Task CommittedMoveReplacesTheOriginOnce(string original)
    {
        await using var store = await CreateAsync(original);
        var change = Move();
        var first = await DeliverAsync(store, change);
        first.Url.ShouldBe(Published);
        first.Stamp.ShouldNotBe("initial");
        (await DeliverAsync(store, change)).ShouldBe(first);
    }

    [Theory]
    [InlineData("https://storage.invalid/uploads/public/" + Key)]
    [InlineData("https://storage.invalid/public/" + Key)]
    [InlineData("https://storage.invalid/private/" + Key)]
    [InlineData("https://storage.invalid/staging/" + Key)]
    [InlineData("https://storage.invalid/uploads/prefix-" + Key)]
    [InlineData("https://storage.invalid/uploads/new.png?old=/" + Key)]
    [InlineData("https://storage.invalid/uploads/new.png#/" + Key)]
    [InlineData("https://storage.invalid/uploads/" + Key + ".new")]
    public async Task ANewSelectionMustSurviveAnEarlierMove(string selected)
    {
        await using var store = await CreateAsync(selected);
        var current = await DeliverAsync(store, Move());
        current.Url.ShouldBe(selected);
        current.Stamp.ShouldBe("initial");
    }

    [Fact]
    public async Task APathStyleReferenceRequiresAConsistentPublicAsset()
    {
        await using var store = await CreateAsync(BucketLink);
        var change = Move();
        FileStorageKeyChangedIntegrationEvent[] rejected =
        [
            change with { TenantId = "other" },
            change with { OwnerId = Guid.NewGuid() },
            change with { OwnerType = "Product" },
            change with { FileAssetId = Guid.NewGuid() },
            change with { Source = "Other" },
            change with { Visibility = Visibility.Private },
            change with { NewPublicUrl = null },
            change with { NewPublicUrl = "https://static.example.invalid/assets/other.png" },
            change with { NewPublicUrl = Published + "/child", NewStorageKey = "public/" + Key + "/child" },
            change with { NewStorageKey = "public/tenants/other/user/other.png" }
        ];
        foreach (var invalid in rejected)
        {
            var current = await DeliverAsync(store, invalid);
            current.Url.ShouldBe(BucketLink);
            current.Stamp.ShouldBe("initial");
        }
    }

    private static async Task<IdentityAcceptanceStore> CreateAsync(string url)
    {
        var store = new IdentityAcceptanceStore();
        await store.InitializeAsync();
        await using var scope = store.Open();
        scope.Users.Add(new GhaylUser
        {
            Id = User.ToString("D"),
            UserName = "avatar-owner",
            Email = "avatar-owner@example.invalid",
            ImageUrl = new Uri(url, UriKind.Absolute),
            ConcurrencyStamp = "initial"
        });
        await scope.SaveChangesAsync(TestContext.Current.CancellationToken);
        return store;
    }

    private static async Task<(string? Url, string? Stamp)> DeliverAsync(
        IdentityAcceptanceStore store, FileStorageKeyChangedIntegrationEvent message)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var scope = store.Open();
        await new FileStorageKeyChangedAvatarHandler(scope).HandleAsync(message, ct);
        await using var reader = store.Open();
        var account = await reader.Users.AsNoTracking().SingleAsync(ct);
        return (account.ImageUrl?.OriginalString, account.ConcurrencyStamp);
    }
}
