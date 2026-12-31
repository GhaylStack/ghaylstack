using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Catalog.Contracts.v1.Products;
using GhaylStack.Modules.Catalog.Data;
using GhaylStack.Modules.Catalog.Domain;
using GhaylStack.Modules.Catalog.Domain.Events;
using GhaylStack.Modules.Catalog.Features.v1.Products.ListTrashedProducts;
using GhaylStack.Modules.Catalog.IntegrationEventHandlers;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Catalog.Tests.Acceptance;

public sealed class ProductFileContractTests
{
    private const string Tenant = "catalog-a";
    private const string Other = "catalog-b";
    private const string Old = "private/item.png";
    private const string Next = "public/item.png";
    private const string PublicLink = "https://media.invalid/public/item.png";
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void UnicodeDetailsAndCurrencyOnlyChangesKeepEventSnapshotsAndUtcTimes()
    {
        var product = Product.Create("  p-7 ", " .\U00010400 / ٣...Café! ", "  ", Guid.NewGuid(),
            Guid.NewGuid(), new Money(12.3456m, "omr"), int.MaxValue);

        var created = Assert.IsType<ProductCreatedDomainEvent>(Assert.Single(product.DomainEvents));
        Assert.Equal(7, product.Id.Version);
        Assert.Equal(product.Id, created.ProductId);
        Assert.Equal("P-7", created.Sku);
        Assert.Equal(".\U00010400 / ٣...Café!", created.Name);
        Assert.Equal("\U00010428-٣-café", product.Slug);
        Assert.Equal(string.Empty, product.Description);
        Assert.Equal(created.OccurredOnUtc.UtcDateTime, product.CreatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, product.CreatedAtUtc.Kind);
        Assert.Null(product.UpdatedAtUtc);

        product.ChangePrice(new Money(12.3456m, "USD"));
        var price = Assert.IsType<ProductPriceChangedDomainEvent>(product.DomainEvents.Last());
        Assert.Equal(12.3456m, price.OldAmount);
        Assert.Equal(price.OldAmount, price.NewAmount);
        Assert.Equal("USD", price.Currency);
        Assert.Equal(price.OccurredOnUtc.UtcDateTime, product.UpdatedAtUtc);
        product.AdjustStock(0);
        var adjustment = Assert.IsType<ProductStockAdjustedDomainEvent>(product.DomainEvents.Last());
        Assert.Equal(int.MaxValue, adjustment.OldStock);
        Assert.Equal(adjustment.OldStock, adjustment.NewStock);
        Assert.Equal(0, adjustment.Delta);
        Assert.Equal(adjustment.OccurredOnUtc.UtcDateTime, product.UpdatedAtUtc);

        var stamp = product.UpdatedAtUtc;
        Assert.Throws<InvalidOperationException>(() => product.AdjustStock(1));
        Assert.Throws<ArgumentException>("categoryId", () =>
            product.Update("Changed", null, Guid.NewGuid(), Guid.Empty, false));
        Assert.Equal(created.Name, product.Name);
        Assert.Equal(int.MaxValue, product.Stock);
        Assert.Equal(stamp, product.UpdatedAtUtc);
        Assert.Equal(new[] { created.EventId, price.EventId, adjustment.EventId },
            product.DomainEvents.Select(item => item.EventId));
    }

    [Fact]
    public void RepeatedRanksAndRemovalsPreserveTheLiveViewAndPromoteByRank()
    {
        var product = Item("cover");
        var view = product.Images;
        var first = product.AddImage(null, "  a  ");
        var second = product.AddImage(Guid.Empty, "b");
        var third = product.AddImage(null, "c");
        var fourth = product.AddImage(null, "d");
        product.ReorderImages([fourth.Id, second.Id, Guid.NewGuid(), fourth.Id]);

        Assert.Same(view, product.Images);
        Assert.Equal(new[] { first.Id, second.Id, third.Id, fourth.Id }, view.Select(row => row.Id));
        Assert.Equal(new[] { 3, 1, 4, 2 }, view.Select(row => row.SortOrder));
        Assert.Equal("a", product.ThumbnailUrl);
        if (view is IList<ProductImage> list)
            Assert.True(list.IsReadOnly);
        product.RemoveImage(first.Id);
        Assert.Equal("b", product.ThumbnailUrl);
        var last = product.AddImage(null, "e");
        Assert.Equal(5, last.SortOrder);
        product.ReorderImages([]);
        Assert.Equal(new[] { 0, 2, 1, 3 }, view.Select(row => row.SortOrder));
        Assert.Equal(second.Id, Assert.Single(view, row => row.IsThumbnail).Id);
        Assert.Single(product.DomainEvents);
    }

    [Fact]
    public async Task TrashProjectsOnlyLocalDeletedRowsWithSortedImagesAndRestorableMetadata()
    {
        using var store = new Store();
        await store.InitializeAsync();
        var earlier = Item("earlier");
        var later = Item("later");
        later.Update(" Updated! ", null, later.BrandId, later.CategoryId, false);
        var cover = later.AddImage(Guid.NewGuid(), "cover");
        var detail = later.AddImage(null, "detail");
        later.ReorderImages([detail.Id]);
        await store.InsertAsync(earlier, 2);
        await store.InsertAsync(later, 4);
        await store.InsertAsync(Item("live"));
        await store.InsertAsync(Item("foreign"), 6, Other);

        await using var db = store.Open();
        var handler = new ListTrashedProductsQueryHandler(dbContext: db);
        var page = await handler.Handle(new ListTrashedProductsQuery(1, 1), Token);
        Assert.Equal(2L, page.TotalCount);
        Assert.Equal(2, page.TotalPages);
        Assert.True(page.HasNext);
        Assert.False(page.HasPrevious);
        var row = Assert.Single(page.Items);
        Assert.Equal(later.Id, row.Id);
        Assert.Equal("updated", row.Slug);
        Assert.False(row.IsActive);
        Assert.Equal(later.Price.Amount, row.Price.Amount);
        Assert.Equal(later.Price.Currency, row.Price.Currency);
        Assert.Equal(later.DeletedOnUtc, row.DeletedOnUtc);
        Assert.Equal("catalog-editor", row.DeletedBy);
        Assert.Equal(cover.Url, row.ThumbnailUrl);
        Assert.Equal(new[] { detail.Id, cover.Id }, row.Images.Select(image => image.Id));
        Assert.Equal(cover.FileAssetId, Assert.Single(row.Images, image => image.IsThumbnail).FileAssetId);
        var second = await handler.Handle(new(2, 1), Token);
        Assert.Equal(earlier.Id, Assert.Single(second.Items).Id);
        Assert.True(second.HasPrevious);
        Assert.False(second.HasNext);
        Assert.Empty(db.ChangeTracker.Entries());

        later.ClearDomainEvents();
        later.Restore();
        Assert.False(later.IsDeleted);
        Assert.Null(later.DeletedBy);
        Assert.Null(later.DeletedOnUtc);
        Assert.False(later.IsActive);
        Assert.Equal(cover.Url, later.ThumbnailUrl);
        Assert.Empty(later.DomainEvents);
    }

    [Theory]
    [InlineData(0, 201, 1, 20, true)]
    [InlineData(-1, 0, 1, 20, true)]
    [InlineData(1, 200, 1, 200, true)]
    [InlineData(int.MaxValue, 200, int.MaxValue, 200, false)]
    public async Task TrashKeepsRequestedPageBeyondTheEndAndNormalizesOnlyInvalidInputs(
        int number, int size, int expectedPage, int expectedSize, bool hasItem)
    {
        using var store = new Store();
        await store.InitializeAsync();
        await store.InsertAsync(Item("retired"), 1);
        await using var db = store.Open();

        var page = await new ListTrashedProductsQueryHandler(db).Handle(new(number, size), Token);

        Assert.Equal(expectedPage, page.PageNumber);
        Assert.Equal(expectedSize, page.PageSize);
        Assert.Equal(1L, page.TotalCount);
        Assert.Equal(1, page.TotalPages);
        if (hasItem)
            Assert.Single(page.Items);
        else
            Assert.Empty(page.Items);
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACommittedMoveUpdatesOnlyMatchingOwnersInTheSelectedTenantAndReplayIsIdle(bool scoped)
    {
        using var store = new Store();
        await store.InitializeAsync();
        var asset = Guid.NewGuid();
        var trash = Item("trash");
        var live = Item("live");
        var foreign = Item("foreign");
        var cover = trash.AddImage(asset, "https://previous.invalid/" + Old);
        var plain = trash.AddImage(asset, Old);
        var stale = trash.AddImage(asset, "not-" + Old);
        var query = trash.AddImage(asset, Old + "?preview");
        var different = trash.AddImage(Guid.NewGuid(), Old);
        var external = trash.AddImage(null, Old);
        var local = live.AddImage(asset, Old);
        var isolated = foreign.AddImage(asset, Old);
        await store.InsertAsync(trash, 5);
        await store.InsertAsync(live);
        await store.InsertAsync(foreign, 5, Other);
        var message = Move(asset) with { OwnerId = scoped ? trash.Id : null, NewPublicUrl = PublicLink };
        await using var db = store.Open();
        var saves = 0;
        db.SavingChanges += (_, _) => saves++;
        var handler = new FileStorageKeyChangedProductImageHandler(db: db);

        await handler.HandleAsync(message, Token);
        await handler.HandleAsync(message, Token);

        Assert.Equal(1, saves);
        await using var verify = store.Open();
        var urls = await verify.Set<ProductImage>().ToDictionaryAsync(image => image.Id, image => image.Url, Token);
        Assert.Equal(PublicLink, urls[cover.Id]);
        Assert.Equal(PublicLink, urls[plain.Id]);
        Assert.Equal(stale.Url, urls[stale.Id]);
        Assert.Equal(query.Url, urls[query.Id]);
        Assert.Equal(Old, urls[different.Id]);
        Assert.Equal(Old, urls[external.Id]);
        Assert.Equal(scoped ? Old : PublicLink, urls[local.Id]);
        Assert.False(urls.ContainsKey(isolated.Id));
        var deleted = Assert.Single((await new ListTrashedProductsQueryHandler(verify).Handle(new(), Token)).Items);
        Assert.Equal(PublicLink, deleted.ThumbnailUrl);
        Assert.Equal(trash.UpdatedAtUtc, deleted.UpdatedAtUtc);
        Assert.Equal(trash.DeletedOnUtc, deleted.DeletedOnUtc);
        await using var remote = store.Open(Other);
        Assert.Equal(Old, (await remote.Set<ProductImage>().SingleAsync(Token)).Url);
    }

    [Theory]
    [InlineData(Tenant, Other)]
    [InlineData(Other, Tenant)]
    public async Task ALinkWithConflictingTenantOwnershipCannotBeRewritten(string ownerTenant, string imageTenant)
    {
        using var store = new Store();
        await store.InitializeAsync();
        var product = Item("crossed");
        await store.InsertAsync(product, tenant: ownerTenant);
        var asset = Guid.NewGuid();
        var image = product.AddImage(asset, Old);
        // The physical foreign key covers only the product ID. Seed each side under
        // its own scope to exercise both filters independently.
        await using (var seed = store.Open(imageTenant))
        {
            seed.Set<ProductImage>().Add(image);
            await seed.SaveChangesAsync(Token);
        }

        await using var db = store.Open();
        db.SavingChanges += (_, _) => throw new InvalidOperationException("Unexpected write across tenants.");
        await new FileStorageKeyChangedProductImageHandler(db).HandleAsync(Move(asset), Token);

        await using var verify = store.Open(imageTenant);
        var stored = await verify.Set<ProductImage>().SingleAsync(Token);
        Assert.Equal(product.Id, stored.ProductId);
        Assert.Equal(Old, stored.Url);
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("//untrusted.invalid/image")]
    [InlineData("https://user@media.invalid/item.png")]
    [InlineData("file:///image")]
    [InlineData("https://media.invalid/\nimage")]
    [InlineData("images\\cover.png")]
    [InlineData("https://[")]
    [InlineData(Old)]
    public async Task InvalidOrIdenticalTargetsCauseNoPersistence(string candidate)
    {
        using var store = new Store();
        await store.InitializeAsync();
        var product = Item("image");
        var asset = Guid.NewGuid();
        product.AddImage(asset, Old);
        await store.InsertAsync(product);
        await using var db = store.Open();
        db.SavingChanges += (_, _) => throw new InvalidOperationException("Unexpected save.");

        await new FileStorageKeyChangedProductImageHandler(db)
            .HandleAsync(Move(asset) with { NewPublicUrl = candidate }, Token);

        Assert.False(db.ChangeTracker.HasChanges());
        await using var verify = store.Open();
        Assert.Equal(Old, (await verify.Set<ProductImage>().SingleAsync(Token)).Url);
    }

    [Fact]
    public async Task RejectedEnvelopesDoNoWorkAndValidMessagesRespectCancellation()
    {
        using var store = new Store();
        await store.InitializeAsync();
        await using var db = store.Open();
        var handler = new FileStorageKeyChangedProductImageHandler(db);
        var message = Move(Guid.NewGuid());
        var cancelled = new CancellationToken(true);
        FileStorageKeyChangedIntegrationEvent[] ignored =
        [
            message with { Source = "files" },
            message with { OwnerType = "User" },
            message with { TenantId = null },
            message with { TenantId = "CATALOG-A" },
            message with { TenantId = Other },
            message with { FileAssetId = Guid.Empty },
            message with { OldStorageKey = "\t" },
            message with { NewStorageKey = "" },
            message with { Visibility = Visibility.Private, NewPublicUrl = PublicLink }
        ];
        foreach (var invalid in ignored)
            await handler.HandleAsync(invalid, cancelled);

        var missing = await Assert.ThrowsAsync<ArgumentNullException>(() => handler.HandleAsync(null!, cancelled));
        Assert.Equal("event", missing.ParamName?.TrimStart('@'));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handler.HandleAsync(message, cancelled));
        var list = new ListTrashedProductsQueryHandler(db);
        await Assert.ThrowsAsync<ArgumentNullException>("query",
            async () => await list.Handle(null!, cancelled).ConfigureAwait(true));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => list.Handle(new(), cancelled).AsTask());
        Assert.Empty(db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task AFailedBatchCanBeRetriedWithTheSameMessageAndPreservesEachPrivatePrefix()
    {
        using var store = new Store();
        await store.InitializeAsync();
        var asset = Guid.NewGuid();
        var product = Item("retry");
        var bare = product.AddImage(asset, Next);
        var path = product.AddImage(asset, "/files/" + Next);
        var absolute = product.AddImage(asset, "https://media.invalid/" + Next);
        await store.InsertAsync(product);
        var message = Move(asset) with { OldStorageKey = Next, NewStorageKey = Old, Visibility = Visibility.Private };
        var failure = new DbUpdateException("Write interrupted.");
        await using (var failed = store.Open())
        {
            failed.SavingChanges += (_, _) => throw failure;
            var handler = new FileStorageKeyChangedProductImageHandler(failed);
            Assert.Same(failure, await Assert.ThrowsAsync<DbUpdateException>(() => handler.HandleAsync(message, Token)));
        }

        await using (var retry = store.Open())
        {
            var original = await retry.Set<ProductImage>().AsNoTracking().ToListAsync(Token);
            Assert.All(original, image => Assert.EndsWith(Next, image.Url, StringComparison.Ordinal));
            await new FileStorageKeyChangedProductImageHandler(retry).HandleAsync(message, Token);
        }

        await using var verify = store.Open();
        var urls = await verify.Set<ProductImage>().ToDictionaryAsync(image => image.Id, image => image.Url, Token);
        Assert.Equal(Old, urls[bare.Id]);
        Assert.Equal("/files/" + Old, urls[path.Id]);
        Assert.Equal("https://media.invalid/" + Old, urls[absolute.Id]);
    }

    private static FileStorageKeyChangedIntegrationEvent Move(Guid asset) =>
        new(Guid.NewGuid(), DateTime.UtcNow, Tenant, "catalog-move", "Files", asset,
            "pRoDuCt", null, Old, Next, Visibility.Public);

    private static Product Item(string name) =>
        Product.Create(name, name, null, Guid.NewGuid(), Guid.NewGuid(), new Money(3.125m, "OMR"), 7);

    // SQLite cannot order DateTimeOffset directly. Only the fixture's UTC deletion dates
    // use a sortable integer mapping. The tenant filters and production query run unchanged.
    public sealed class UtcDates(ModelCustomizerDependencies dependencies) : RelationalModelCustomizer(dependencies)
    {
        public override void Customize(ModelBuilder modelBuilder, DbContext context)
        {
            ArgumentNullException.ThrowIfNull(modelBuilder);
            base.Customize(modelBuilder, context);
            modelBuilder.Entity<Product>().Property(row => row.DeletedOnUtc).HasConversion<long>();
        }
    }

    private sealed class Store : IDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");

        internal CatalogDbContext Open(string tenant = Tenant)
        {
            var accessor = new StaticMultiTenantContextAccessor<AppTenantInfo>(new AppTenantInfo(tenant, tenant, tenant)
            {
                IsActive = true,
                ConnectionString = string.Empty
            });
            var options = new DbContextOptionsBuilder<CatalogDbContext>().UseSqlite(_connection)
                .ReplaceService<IModelCustomizer, UtcDates>().Options;
            var environment = Substitute.For<IHostEnvironment>();
            environment.EnvironmentName.Returns(Environments.Development);
            return new CatalogDbContext(accessor, options, Options.Create(new DatabaseOptions()), environment);
        }

        internal async Task InitializeAsync()
        {
            await _connection.OpenAsync(Token).ConfigureAwait(false);
            using var db = Open();
            await db.Database.EnsureCreatedAsync(Token).ConfigureAwait(false);
        }

        internal async Task InsertAsync(Product product, int deletedDay = 0, string tenant = Tenant)
        {
            using var db = Open(tenant);
            var entry = db.Products.Add(product);
            if (deletedDay != 0)
            {
                entry.Property(row => row.IsDeleted).CurrentValue = true;
                entry.Property(row => row.DeletedOnUtc).CurrentValue =
                    new DateTimeOffset(2025, 3, deletedDay, 12, 0, 0, TimeSpan.Zero);
                entry.Property(row => row.DeletedBy).CurrentValue = "catalog-editor";
            }
            await db.SaveChangesAsync(Token).ConfigureAwait(false);
        }

        public void Dispose() => _connection.Dispose();
    }
}
