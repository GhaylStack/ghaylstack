using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Persistence.Context;
using GhaylStack.Framework.Persistence.Inteceptors;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Shouldly;
using Xunit;

namespace GhaylStack.Framework.Tests.Persistence;

public sealed class PersistenceTenantBoundaryTests
{
    [Fact]
    public async Task SharedTableAppliesTenantAndVisibilityFiltersAndPerTenantUniqueness()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(token);
        using var first = new TenantStore("first", connection);
        using var second = new TenantStore("second", connection);
        await first.Database.EnsureCreatedAsync(token);
        var sameName = new Document { Name = "Invoice" };
        first.AddRange(sameName, new Document { Name = "Draft", Visible = false }, new Country { Id = 25 });
        await first.SaveChangesAsync(token);
        first.Entry(sameName).Property("TenantId").CurrentValue.ShouldBe("first");
        second.Add(new Document { Name = "Invoice" });
        await second.SaveChangesAsync(token);

        var firstIds = await first.Set<Document>().Select(row => row.Id).ToListAsync(token);
        firstIds.ShouldBe([sameName.Id]);
        (await second.Set<Document>().AnyAsync(row => row.Id == sameName.Id, token)).ShouldBeFalse();
        var summary = await second.Set<Country>().Select(country => new Report(country.Id)).SingleAsync(token);
        summary.Value.ShouldBe(25);

        var document = first.Model.FindEntityType(typeof(Document)).ShouldNotBeNull();
        var key = document.GetIndexes().Single(index => index.IsUnique);
        key.Properties.Select(property => property.Name).ShouldBe(["Name", "TenantId"]);
        first.Model.FindEntityType(typeof(Country))!.FindProperty("TenantId").ShouldBeNull();
        first.Model.FindEntityType(typeof(Report))!.FindProperty("TenantId").ShouldBeNull();
        first.Model.FindEntityType(typeof(Details))!.FindProperty("TenantId").ShouldBeNull();
        first.Model.FindEntityType("DocumentLinks")!.FindProperty("TenantId").ShouldNotBeNull();
    }

    [Fact]
    public async Task TenantMismatchAndCancellationCannotPersistWrites()
    {
        var token = TestContext.Current.CancellationToken;
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(token);
        using var scope = new TenantStore("first", connection);
        await scope.Database.EnsureCreatedAsync(token);
        var entry = scope.Add(new Document { Name = "Original" });
        entry.Property("TenantId").CurrentValue = "second";
        await Should.ThrowAsync<MultiTenantException>(() => scope.SaveChangesAsync(token));
        scope.ChangeTracker.Clear();
        scope.Add(new Document { Name = "Cancelled" });
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => scope.SaveChangesAsync(canceled.Token));
        (await scope.Set<Document>().CountAsync(token)).ShouldBe(0);
        using var second = new TenantStore("second", connection);
        (await second.Set<Document>().CountAsync(token)).ShouldBe(0);
    }

    [Fact]
    public async Task AuditStampsOneInstantAndSoftDeletePreservesOwnedRows()
    {
        var token = TestContext.Current.CancellationToken;
        var actor = Substitute.For<ICurrentUser>();
        var userId = Guid.NewGuid();
        actor.IsAuthenticated().Returns(true);
        actor.GetUserId().Returns(userId);
        var clock = new CountingClock();
        var interceptor = new AuditableEntitySaveChangesInterceptor(actor, clock);
        using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(token);
        using var store = new TenantStore("first", connection, interceptor);
        await store.Database.EnsureCreatedAsync(token);
        var one = new Document { Name = "One" };
        one.Parts.Add(new Part { Id = 4 });
        var two = new Document { Name = "Two" };
        CreatePair(store, one, two);
        one.CreatedOnUtc.ShouldBe(two.CreatedOnUtc);
        one.CreatedBy.ShouldBe(userId.ToString());
        clock.Reads.ShouldBe(1);

        actor.IsAuthenticated().Returns(false);
        one.Detail.Value = 42;
        await store.SaveChangesAsync(token);
        one.LastModifiedOnUtc.ShouldBe(DateTimeOffset.UnixEpoch.AddMinutes(2));
        one.LastModifiedBy.ShouldBeNull();
        two.LastModifiedOnUtc.ShouldBeNull();
        store.Remove(one);
        await store.SaveChangesAsync(token);
        clock.Reads.ShouldBe(3);
        one.IsDeleted.ShouldBeTrue();
        one.DeletedOnUtc.ShouldBe(DateTimeOffset.UnixEpoch.AddMinutes(3));
        one.DeletedBy.ShouldBeNull();
        store.ChangeTracker.Clear();
        (await store.Set<Document>().CountAsync(token)).ShouldBe(1);
        var deleted = await store.Set<Document>().IgnoreQueryFilters([QueryFilters.SoftDelete])
            .SingleAsync(row => row.Id == one.Id, token);
        deleted.Detail.Value.ShouldBe(42);
        deleted.Parts.Single().Id.ShouldBe(4);
        using var second = new TenantStore("second", connection);
        (await second.Set<Document>().IgnoreQueryFilters([QueryFilters.SoftDelete]).CountAsync(token)).ShouldBe(0);
    }

    [Fact]
    public async Task CompositeOwnerKeysSeparateUnrelatedChangesInTheSameSave()
    {
        var token = TestContext.Current.CancellationToken;
        var actor = Substitute.For<ICurrentUser>();
        var clock = new CountingClock();
        var audit = new AuditableEntitySaveChangesInterceptor(actor, clock);
        using var db = new CompositeStore(audit);
        await db.Database.OpenConnectionAsync(token);
        await db.Database.EnsureCreatedAsync(token);
        var first = new Document { Name = "A", Id = 1 };
        var second = new Document { Name = "A", Id = 2 };
        var third = new Document { Name = "B", Id = 1 };
        db.AddRange(first, second, third);
        await db.SaveChangesAsync(token);

        second.Detail.Value = 12;
        db.Remove(third);
        await db.SaveChangesAsync(token);
        first.LastModifiedOnUtc.ShouldBeNull();
        second.LastModifiedOnUtc.ShouldBe(DateTimeOffset.UnixEpoch.AddMinutes(2));
        third.DeletedOnUtc.ShouldBe(second.LastModifiedOnUtc);
        db.ChangeTracker.Clear();
        var stored = await db.Set<Document>().OrderBy(row => row.Name).ThenBy(row => row.Id).ToListAsync(token);
        stored.Select(row => row.Detail.Value).ShouldBe([0, 12, 0]);
        stored.Select(row => row.IsDeleted).ShouldBe([false, false, true]);
    }

    [Fact]
    public void DedicatedContextsUseTheScopedConnectionAndToolingFallsBackToAString()
    {
        var settings = Options.Create(new DatabaseOptions
        {
            Provider = "POSTGRESQL",
            ConnectionString = "Host=localhost;Database=shared",
            MigrationsAssembly = "Synthetic.Migrations"
        });
        const string target = "Host=localhost;Database=first";
        var tenant = new AppTenantInfo("first", "first") { Id = "first", Identifier = "first", ConnectionString = target };
        var accessor = new StaticMultiTenantContextAccessor<AppTenantInfo>(tenant);
        var host = Substitute.For<IHostEnvironment>();
        using var application = new ServiceCollection()
            .AddScoped<IScopedDbConnectionProvider, ScopedDbConnectionProvider>()
            .BuildServiceProvider();
        using var scope = application.CreateScope();
        var connections = scope.ServiceProvider.GetRequiredService<IScopedDbConnectionProvider>();
        var options = new DbContextOptionsBuilder().UseApplicationServiceProvider(scope.ServiceProvider).Options;
        using var context = new BaseDbContext(accessor, options, settings, host);
        var dedicated = context.Database.GetDbConnection();
        dedicated.ShouldBeSameAs(connections.GetConnection("POSTGRESQL", target));
        dedicated.ShouldNotBeSameAs(connections.GetConnection("POSTGRESQL", settings.Value.ConnectionString));
        using var tooling = new BaseDbContext(accessor, new DbContextOptionsBuilder().Options, settings, host);
        tooling.Database.GetConnectionString().ShouldBe(target);
    }

    private static void CreatePair(TenantStore store, Document one, Document two)
    {
        store.AddRange(one, two);
        store.SaveChanges();
    }

    private sealed class CountingClock : TimeProvider
    {
        public int Reads { get; private set; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddMinutes(++Reads);
    }

    private sealed class TenantStore(string tenant, SqliteConnection connection, params IInterceptor[] interceptors)
        : BaseDbContext(new StaticMultiTenantContextAccessor<AppTenantInfo>(new AppTenantInfo(tenant, tenant) { Id = tenant, Identifier = tenant }),
            new DbContextOptionsBuilder<TenantStore>().UseSqlite(connection).AddInterceptors(interceptors).Options,
            Options.Create(new DatabaseOptions()), Substitute.For<IHostEnvironment>())
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Country>();
            modelBuilder.Entity<Report>().HasNoKey();
            var links = modelBuilder.SharedTypeEntity<Dictionary<string, object>>("DocumentLinks");
            links.IndexerProperty<int>("DocumentId");
            links.IndexerProperty<int>("RelatedId");
            links.HasKey("DocumentId", "RelatedId");
            var document = modelBuilder.Entity<Document>();
            document.HasIndex(row => row.Name).IsUnique();
            document.HasQueryFilter("Visible", row => row.Visible);
            document.OwnsOne(row => row.Detail).ToTable("DocumentDetails");
            document.OwnsMany(row => row.Parts).Property(row => row.Id).ValueGeneratedNever();
            base.OnModelCreating(modelBuilder);
        }
    }

    private sealed class CompositeStore(IInterceptor audit) : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
            => optionsBuilder.UseSqlite("Data Source=:memory:").AddInterceptors(audit);

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            var document = modelBuilder.Entity<Document>();
            document.HasKey(row => new { row.Name, row.Id });
            document.OwnsOne(row => row.Detail).ToTable("CompositeDetails");
            document.Ignore(row => row.Parts);
        }
    }

    internal sealed class Document : IAuditableEntity, ISoftDeletable
    {
        public int Id { get; set; }
        public required string Name { get; set; }
        public bool Visible { get; set; } = true;
        public Details Detail { get; set; } = new();
        public List<Part> Parts { get; } = [];
        public string? CreatedBy { get; set; }
        public DateTimeOffset CreatedOnUtc { get; set; }
        public string? LastModifiedBy { get; set; }
        public DateTimeOffset? LastModifiedOnUtc { get; set; }
        public bool IsDeleted { get; set; }
        public DateTimeOffset? DeletedOnUtc { get; set; }
        public string? DeletedBy { get; set; }
    }

    internal sealed class Details
    {
        public int Value { get; set; }
    }

    internal sealed class Part
    {
        public int Id { get; set; }
    }

    private sealed class Country : IGlobalEntity
    {
        public int Id { get; set; }
    }

    private sealed record Report(int Value);
}
