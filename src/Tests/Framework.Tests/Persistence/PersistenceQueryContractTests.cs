using System.Linq.Expressions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Persistence;
using Microsoft.EntityFrameworkCore;
using Shouldly;
using Xunit;

namespace GhaylStack.Framework.Tests.Persistence;

public sealed class PersistenceQueryContractTests
{
    [Theory]
    [InlineData(int.MinValue, 1, 0)]
    [InlineData(int.MaxValue, -1, 0)]
    [InlineData(1, int.MaxValue, 0)]
    [InlineData(2, int.MaxValue, int.MaxValue)]
    [InlineData(int.MaxValue, int.MaxValue, int.MaxValue)]
    [InlineData(51, 100, 5000)]
    public void OffsetSaturatesWithoutWrapping(int page, int size, int expected)
        => PaginationExtensions.GetOffset(page, size).ShouldBe(expected);

    [Theory]
    [InlineData(null, null, 1, 20, 2, 20)]
    [InlineData(-4, 0, 1, 20, 2, 20)]
    [InlineData(int.MaxValue, 10, 3, 10, 3, 5)]
    [InlineData(int.MaxValue, int.MaxValue, 1, 100, 1, 25)]
    public async Task PageBoundariesReflectFilteredRows(
        int? requestedPage, int? requestedSize, int page, int size, int pages, int items)
    {
        var token = TestContext.Current.CancellationToken;
        using var db = new QueryStore();
        await db.PopulateAsync(token);
        var request = new Page { PageNumber = requestedPage, PageSize = requestedSize };
        var result = await db.Set<Row>().OrderBy(r => r.Id).ToPagedResponseAsync(request, token);
        result.PageNumber.ShouldBe(page);
        result.PageSize.ShouldBe(size);
        result.TotalPages.ShouldBe(pages);
        result.TotalCount.ShouldBe(25);
        result.Items.Count.ShouldBe(items);
        result.Items.First().Id.ShouldBe(1 + ((page - 1) * size));
    }

    [Fact]
    public async Task EmptyResultsAndCancellationAreExplicit()
    {
        var token = TestContext.Current.CancellationToken;
        using var db = new QueryStore();
        await db.PopulateAsync(token);
        var query = db.Set<Row>().Where(row => row.Id < 0);
        var request = new Page { PageNumber = 10, PageSize = 7 };
        var result = await query.ToPagedResponseAsync(request, token);
        result.PageNumber.ShouldBe(1);
        result.TotalPages.ShouldBe(0);
        result.Items.ShouldBeEmpty();
        await Should.ThrowAsync<ArgumentNullException>(() => query.ToPagedResponseAsync(null!, token));
        await Should.ThrowAsync<ArgumentNullException>(() => PaginationExtensions.ToPagedResponseAsync<Row>(null!, request, token));
        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(token);
        await canceled.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => query.ToPagedResponseAsync(request, canceled.Token));
    }

    [Theory]
    [InlineData(" bogus, - group , +id ", 0, "3,5,7,4,6")]
    [InlineData("-unknown, +, ,", 1, "7,6,5,4,3")]
    [InlineData(null, 1, "7,6,5,4,3")]
    public async Task MappedOrderingComposesPredicatesAndProjection(
        string? sort, int defaultInvocations, string expected)
    {
        var token = TestContext.Current.CancellationToken;
        using var db = new QueryStore();
        await db.PopulateAsync(token);
        var specification = new OrderedRows(sort);
        var ids = await db.Set<Row>().ApplySpecification(specification).ToListAsync(token);
        string.Join(',', ids).ShouldBe(expected);
        specification.DefaultInvocations.ShouldBe(defaultInvocations);
        db.ChangeTracker.Entries().ShouldBeEmpty();
    }

    [Fact]
    public async Task ExplicitTrackingAndFilterOverridesApplyOnlyToTheirQuery()
    {
        var token = TestContext.Current.CancellationToken;
        using var db = new QueryStore();
        await db.PopulateAsync(token);
        var rows = await db.Set<Row>().AsNoTracking().ApplySpecification(new ExplicitQuery()).ToListAsync(token);
        rows.Count.ShouldBe(26);
        db.ChangeTracker.Entries<Row>().Count().ShouldBe(26);
        (await db.Set<Row>().ApplySpecification(new EveryRow()).CountAsync(token)).ShouldBe(25);
    }

    [Fact]
    public async Task DefaultSpecificationTracksNothingAndPreservesNamedFilters()
    {
        var token = TestContext.Current.CancellationToken;
        using var db = new QueryStore();
        await db.PopulateAsync(token);
        var rows = await db.Set<Row>().ApplySpecification(new EveryRow()).ToListAsync(token);
        rows.Count.ShouldBe(25);
        db.ChangeTracker.Entries().ShouldBeEmpty();
        Should.Throw<InvalidOperationException>(() => db.Set<Row>().ApplySpecification(new MissingProjection()));
    }

    private sealed class Page : IPagedQuery
    {
        public int? PageNumber { get; set; }
        public int? PageSize { get; set; }
        public string? Sort { get; set; }
    }

    private sealed class Row
    {
        public int Id { get; set; }
        public int Group { get; set; }
    }

    private sealed class QueryStore : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
            => optionsBuilder.UseSqlite("Data Source=:memory:");

        protected override void OnModelCreating(ModelBuilder modelBuilder)
            => modelBuilder.Entity<Row>().HasQueryFilter("Visible", row => row.Id < 26);

        public async Task PopulateAsync(CancellationToken cancellationToken)
        {
            await Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await Database.EnsureCreatedAsync(cancellationToken).ConfigureAwait(false);
            Set<Row>().AddRange(Enumerable.Range(1, 26).Select(id => new Row { Id = id, Group = id % 2 }));
            await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            ChangeTracker.Clear();
        }
    }

    private sealed class EveryRow : GhaylStack.Framework.Persistence.Specifications.Specification<Row>;

    private sealed class ExplicitQuery : ISpecification<Row>
    {
        public Expression<Func<Row, bool>>? Criteria => null;
        public IReadOnlyList<Expression<Func<Row, object>>> Includes => [];
        public IReadOnlyList<string> IncludeStrings => [];
        public IReadOnlyList<OrderExpression<Row>> OrderExpressions => [];
        public bool AsNoTracking => false;
        public bool AsSplitQuery => true;
        public bool IgnoreQueryFilters => true;
    }

    private sealed class MissingProjection : Specification<Row, int>;

    private sealed class OrderedRows : Specification<Row, int>
    {
        public int DefaultInvocations { get; private set; }

        public OrderedRows(string? sort)
        {
            Where(left => left.Id > 2);
            Where(right => right.Id <= 7);
            ApplySortingOverride(sort, DefaultSort, new Dictionary<string, Expression<Func<Row, object>>>
            {
                ["group"] = row => row.Group,
                ["id"] = row => row.Id
            });
            Select(row => row.Id);
        }

        private void DefaultSort()
        {
            DefaultInvocations++;
            OrderByDescending(row => row.Id);
        }
    }
}
