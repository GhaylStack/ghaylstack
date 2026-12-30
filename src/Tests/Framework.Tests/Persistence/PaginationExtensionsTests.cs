using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Persistence;
using Shouldly;
using Xunit;

namespace Framework.Tests.Persistence;

public sealed class PaginationExtensionsTests
{
    private sealed class Item
    {
        public int Value { get; init; }
    }

    private sealed class PagedQuery : IPagedQuery
    {
        public int? PageNumber { get; set; }
        public int? PageSize { get; set; }
        public string? Sort { get; set; }
    }

    private static TestAsyncEnumerable<Item> Source(int count) =>
        new(Enumerable.Range(1, count).Select(value => new Item { Value = value }));

    [Fact]
    public async Task ToPagedResponseAsync_Should_ReturnRequestedPage_When_ValidParameters()
    {
        var request = new PagedQuery { PageNumber = 2, PageSize = 10 };
        var page = await Source(25).ToPagedResponseAsync(request, TestContext.Current.CancellationToken);

        page.PageNumber.ShouldBe(2);
        page.PageSize.ShouldBe(10);
        page.TotalCount.ShouldBe(25);
        page.TotalPages.ShouldBe(3);
        page.Items.Count.ShouldBe(10);
        page.Items.First().Value.ShouldBe(11);
        page.HasNext.ShouldBeTrue();
        page.HasPrevious.ShouldBeTrue();
    }

    [Fact]
    public async Task ToPagedResponseAsync_Should_DefaultPageSizeTo20_When_NotProvided()
    {
        var page = await Source(50).ToPagedResponseAsync(new PagedQuery(), TestContext.Current.CancellationToken);

        page.PageNumber.ShouldBe(1);
        page.PageSize.ShouldBe(20);
        page.Items.Count.ShouldBe(20);
    }

    [Fact]
    public async Task ToPagedResponseAsync_Should_NormalizeNonPositivePage_To1()
    {
        var request = new PagedQuery { PageNumber = -5, PageSize = -3 };
        var page = await Source(50).ToPagedResponseAsync(request, TestContext.Current.CancellationToken);

        page.PageNumber.ShouldBe(1);
        page.PageSize.ShouldBe(20);
    }

    [Fact]
    public async Task ToPagedResponseAsync_Should_CapPageSizeAt100_When_Exceeded()
    {
        var request = new PagedQuery { PageNumber = 1, PageSize = 500 };
        var page = await Source(120).ToPagedResponseAsync(request, TestContext.Current.CancellationToken);

        page.PageSize.ShouldBe(100);
        page.Items.Count.ShouldBe(100);
    }

    [Fact]
    public async Task ToPagedResponseAsync_Should_ClampPageToLastPage_When_BeyondRange()
    {
        var request = new PagedQuery { PageNumber = 99, PageSize = 10 };
        var page = await Source(25).ToPagedResponseAsync(request, TestContext.Current.CancellationToken);

        page.PageNumber.ShouldBe(3);
        page.Items.Count.ShouldBe(5);
        page.HasNext.ShouldBeFalse();
    }

    [Fact]
    public async Task ToPagedResponseAsync_Should_ReturnEmpty_When_NoItems()
    {
        var request = new PagedQuery { PageNumber = 1, PageSize = 10 };
        var page = await Source(0).ToPagedResponseAsync(request, TestContext.Current.CancellationToken);

        page.TotalCount.ShouldBe(0);
        page.TotalPages.ShouldBe(0);
        page.Items.ShouldBeEmpty();
        page.HasNext.ShouldBeFalse();
        page.HasPrevious.ShouldBeFalse();
    }

    [Fact]
    public async Task ToPagedResponseAsync_Should_ReturnEmptyFirstPage_When_NoItemsAndPageNumberIsIntMax()
    {
        var request = new PagedQuery { PageNumber = int.MaxValue, PageSize = 100 };
        var page = await Source(0).ToPagedResponseAsync(request, TestContext.Current.CancellationToken);

        page.Items.ShouldBeEmpty();
        page.TotalCount.ShouldBe(0);
        page.TotalPages.ShouldBe(0);
        page.PageNumber.ShouldBe(1);
        page.PageSize.ShouldBe(100);
        page.HasNext.ShouldBeFalse();
        page.HasPrevious.ShouldBeFalse();
    }

    [Fact]
    public async Task ToPagedResponseAsync_Should_ClampToLastPage_When_PageNumberIsIntMax()
    {
        var request = new PagedQuery { PageNumber = int.MaxValue, PageSize = 100 };
        var page = await Source(250).ToPagedResponseAsync(request, TestContext.Current.CancellationToken);

        page.PageNumber.ShouldBe(3);
        page.Items.Count.ShouldBe(50);
        page.Items.First().Value.ShouldBe(201);
    }

    [Theory]
    [InlineData(1, 20, 0)]
    [InlineData(3, 10, 20)]
    [InlineData(0, 10, 0)]
    [InlineData(-5, 10, 0)]
    [InlineData(21474837, 100, 2147483600)]
    [InlineData(21474838, 100, int.MaxValue)]
    [InlineData(int.MaxValue, 100, int.MaxValue)]
    [InlineData(int.MaxValue, int.MaxValue, int.MaxValue)]
    public void GetOffset_Should_NeverOverflow_When_PageNumberIsLarge(int pageNumber, int pageSize, int expected)
    {
        var offset = PaginationExtensions.GetOffset(pageNumber, pageSize);
        offset.ShouldBe(expected);
    }

    [Fact]
    public async Task ToPagedResponseAsync_Should_Throw_When_SourceOrPaginationNull()
    {
        IQueryable<Item> oneItem = Source(1);

        await Should.ThrowAsync<ArgumentNullException>(() => oneItem.ToPagedResponseAsync(null!));
        await Should.ThrowAsync<ArgumentNullException>(() =>
            PaginationExtensions.ToPagedResponseAsync<Item>(null!, new PagedQuery()));
    }
}
