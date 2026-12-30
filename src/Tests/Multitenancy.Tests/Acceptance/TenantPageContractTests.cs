using System.Data.Common;
using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenants;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Multitenancy.Features.v1.GetTenants;
using GhaylStack.Modules.Multitenancy.Provisioning;
using GhaylStack.Modules.Multitenancy.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace GhaylStack.Modules.Multitenancy.Tests.Acceptance;

public sealed class TenantPageContractTests
{
    private const string Marker = "synthetic-projection-marker";

    [Fact]
    public async Task Null_query_is_rejected_before_the_catalog_is_read()
    {
        var token = TestContext.Current.CancellationToken;
        var probe = new Commands();
        using var context = await CatalogAsync(probe, token);
        await Assert.ThrowsAsync<ArgumentNullException>("query", () => Service(context).GetAllAsync(null!, token));
        Assert.Empty(probe.Reads);
    }

    [Fact]
    public async Task A_missing_name_stays_null_in_the_redacted_result()
    {
        var token = TestContext.Current.CancellationToken;
        var probe = new Commands();
        using var context = await CatalogAsync(probe, token);
        context.Set<AppTenantInfo>().Add(new AppTenantInfo("d", "alias-d")
        {
            Name = null, AdminEmail = "d@example.invalid", ConnectionString = Marker,
            Issuer = null, ValidUpto = Expiry, IsActive = true,
        });
        await context.SaveChangesAsync(token);
        context.ChangeTracker.Clear();
        probe.Reads.Clear();
        var page = await Service(context).GetAllAsync(new GetTenantsQuery { Sort = "-id", PageSize = 1 }, token);
        var row = Assert.Single(page.Items);
        Assert.Equal("d", row.Id);
        Assert.Null(row.Name);
        Assert.Null(row.Issuer);
        Assert.True(string.IsNullOrEmpty(row.ConnectionString));
        Assert.Equal(["Id DESC"], OrderTerms(probe));
    }

    [Fact]
    public async Task Default_order_breaks_name_ties_by_id_before_paging_and_redacts_at_the_provider()
    {
        var token = TestContext.Current.CancellationToken;
        var probe = new Commands();
        using var context = await CatalogAsync(probe, token);
        var service = Service(context);

        var first = await service.GetAllAsync(new GetTenantsQuery { PageNumber = 1, PageSize = 2 }, token);
        Assert.Equal(["a", "b"], first.Items.Select(item => item.Id));
        Assert.Equal(3L, first.TotalCount);
        Assert.Equal(2, first.TotalPages);
        Assert.Equal(1, first.PageNumber);
        Assert.Equal(2, first.PageSize);
        Assert.All(first.Items, item => Assert.True(string.IsNullOrEmpty(item.ConnectionString)));
        Assert.DoesNotContain(Marker, JsonSerializer.Serialize(first), StringComparison.Ordinal);
        Assert.Equal(["Name", "Id"], OrderTerms(probe));
        Assert.Empty(context.ChangeTracker.Entries());

        probe.Reads.Clear();
        var last = await service.GetAllAsync(new GetTenantsQuery { PageNumber = 2, PageSize = 2 }, token);
        var row = Assert.Single(last.Items);
        Assert.Equal(2, last.PageNumber);
        Assert.Equal(3L, last.TotalCount);
        Assert.Equal("c", row.Id);
        Assert.Equal("Zulu", row.Name);
        Assert.Equal("c@example.invalid", row.AdminEmail);
        Assert.Null(row.Issuer);
        Assert.Equal(Expiry.AddDays(1), row.ValidUpto);
        Assert.False(row.IsActive);
        Assert.True(string.IsNullOrEmpty(row.ConnectionString));
        Assert.Equal(["Name", "Id"], OrderTerms(probe));
        Assert.Contains(" OFFSET ", probe.Reads[1], StringComparison.Ordinal);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Theory]
    [InlineData(" + iD ", "Id")]
    [InlineData(" - ID ", "Id DESC")]
    [InlineData("+ nAmE", "Name")]
    [InlineData("-Name", "Name DESC")]
    [InlineData(" ADMinEmail ", "AdminEmail")]
    [InlineData("- adminemail", "AdminEmail DESC")]
    [InlineData("+ ConnectionString", "ConnectionString")]
    [InlineData("-connectionstring", "ConnectionString DESC")]
    [InlineData(" issuer ", "Issuer")]
    [InlineData("- ISSUER", "Issuer DESC")]
    [InlineData("+ ValidUpto", "ValidUpto")]
    [InlineData(" - vaLidUpto", "ValidUpto DESC")]
    [InlineData("+ isactive", "IsActive")]
    [InlineData("-isACTIVE", "IsActive DESC")]
    [InlineData(" ,,-Unknown, Identifier,Plan,QuotaLimits", "Name,Id")]
    [InlineData(" , , ", "Name,Id")]
    [InlineData(" , junk , - name , , +ID , other ", "Name DESC,Id")]
    [InlineData(" +isactive,-issuer, -AdminEmail", "IsActive,Issuer DESC,AdminEmail DESC")]
    public async Task Sort_tokens_translate_to_the_requested_columns_without_extra_tie_breakers(
        string sort, string expected)
    {
        var token = TestContext.Current.CancellationToken;
        var probe = new Commands();
        ArgumentNullException.ThrowIfNull(expected);
        using var context = await CatalogAsync(probe, token);
        var result = await Service(context).GetAllAsync(new GetTenantsQuery { Sort = sort }, token);
        Assert.Equal(expected.Split(','), OrderTerms(probe));
        Assert.Equal(3L, result.TotalCount);
        Assert.All(result.Items, item => Assert.True(string.IsNullOrEmpty(item.ConnectionString)));
        Assert.DoesNotContain(Marker, JsonSerializer.Serialize(result), StringComparison.Ordinal);
        Assert.Empty(context.ChangeTracker.Entries());
    }

    [Fact]
    public async Task A_repeated_sort_field_preserves_the_first_direction_and_later_distinct_keys()
    {
        var token = TestContext.Current.CancellationToken;
        var probe = new Commands();
        using var context = await CatalogAsync(probe, token);
        var result = await Service(context).GetAllAsync(
            new GetTenantsQuery { Sort = " - NAME, + name, - Id" }, token);
        Assert.Equal(["c", "b", "a"], result.Items.Select(item => item.Id));
        var order = OrderTerms(probe);
        Assert.Equal("Name DESC", order[0]);
        Assert.Equal("Id DESC", order[^1]);
    }

    [Fact]
    public async Task Service_honors_cancellation_before_reads_and_surfaces_provider_failure()
    {
        var token = TestContext.Current.CancellationToken;
        var probe = new Commands();
        using var context = await CatalogAsync(probe, token);
        var service = Service(context);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(token);
        await source.CancelAsync();
        var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.GetAllAsync(new GetTenantsQuery(), source.Token));
        Assert.Equal(source.Token, cancelled.CancellationToken);

        var failure = new InvalidOperationException("Synthetic query failure");
        probe.Failure = failure;
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.GetAllAsync(new GetTenantsQuery(), token)));
    }

    [Fact]
    public async Task Handler_propagates_cancellation_from_its_service()
    {
        var query = new GetTenantsQuery();
        var service = Substitute.For<ITenantService>();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var pending = new TaskCompletionSource<PagedResponse<TenantDto>>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.GetAllAsync(query, source.Token).Returns(pending.Task);
        var handler = new GetTenantsQueryHandler(service);
        var result = handler.Handle(query, source.Token);
        await source.CancelAsync();
        pending.SetCanceled(source.Token);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result.AsTask());
        Assert.Equal(source.Token, error.CancellationToken);
        await service.Received(1).GetAllAsync(query, source.Token);
    }

    [Fact]
    public async Task Handler_redacts_an_alternate_service_page_without_mutating_its_items_or_metadata()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var service = Substitute.For<ITenantService>();
        var query = new GetTenantsQuery { PageNumber = 3, PageSize = 2, Sort = "-id" };
        var original = new TenantDto
        {
            Id = "alpha", Name = "Sample", ConnectionString = Marker, AdminEmail = "a@example.invalid",
            Issuer = "sample", ValidUpto = Expiry, IsActive = true,
        };
        var page = new PagedResponse<TenantDto>
        {
            PageNumber = 3, PageSize = 2, TotalCount = 8, TotalPages = 4,
            Items = [original, new TenantDto { Id = "beta", Name = "Beta", ConnectionString = null }],
        };
        service.GetAllAsync(query, source.Token).Returns(page);
        var result = await new GetTenantsQueryHandler(service).Handle(query, source.Token);

        Assert.NotSame(page, result);
        Assert.Equal(page.PageNumber, result.PageNumber);
        Assert.Equal(page.PageSize, result.PageSize);
        Assert.Equal(page.TotalCount, result.TotalCount);
        Assert.Equal(page.TotalPages, result.TotalPages);
        Assert.Equal(["alpha", "beta"], result.Items.Select(item => item.Id));
        var clean = result.Items.First();
        Assert.NotSame(original, clean);
        Assert.Equal(original.Name, clean.Name);
        Assert.Equal(original.AdminEmail, clean.AdminEmail);
        Assert.Equal(original.Issuer, clean.Issuer);
        Assert.Equal(original.ValidUpto, clean.ValidUpto);
        Assert.Equal(original.IsActive, clean.IsActive);
        Assert.All(result.Items, item => Assert.True(string.IsNullOrEmpty(item.ConnectionString)));
        Assert.DoesNotContain(Marker, JsonSerializer.Serialize(result), StringComparison.Ordinal);
        Assert.Same(original, page.Items.First());
        Assert.Equal(Marker, original.ConnectionString);
        await service.Received(1).GetAllAsync(query, source.Token);
    }

    private static string[] OrderTerms(Commands probe)
    {
        Assert.Collection(probe.Reads,
            count => Assert.Contains("COUNT(", count, StringComparison.OrdinalIgnoreCase),
            page =>
            {
                var selection = page.Split(" FROM ", StringSplitOptions.None)[0];
                Assert.DoesNotContain("ConnectionString", selection, StringComparison.OrdinalIgnoreCase);
                Assert.Contains(" ORDER BY ", page, StringComparison.Ordinal);
                Assert.Contains(" LIMIT ", page, StringComparison.Ordinal);
            });
        return probe.Reads[1].Split(" ORDER BY ", StringSplitOptions.None)[1]
            .Split(" LIMIT ", StringSplitOptions.None)[0]
            .Split(',', StringSplitOptions.TrimEntries)
            .Select(term => term.Split('.')[^1])
            .ToArray();
    }

    private static readonly DateTime Expiry = new(2031, 3, 7, 0, 15, 31, DateTimeKind.Utc);

    private static async Task<TenantDbContext> CatalogAsync(Commands probe, CancellationToken token)
    {
        var options = new DbContextOptionsBuilder<TenantDbContext>()
            .UseSqlite("Data Source=:memory:")
            .AddInterceptors(probe)
            .Options;
        var context = new TenantDbContext(options);
        try
        {
            await context.Database.OpenConnectionAsync(token).ConfigureAwait(false);
            await context.Database.EnsureCreatedAsync(token).ConfigureAwait(false);
            context.Set<AppTenantInfo>().AddRange(
                Tenant("b", "Alpha", "issuer-b", 3),
                Tenant("a", "Alpha", "issuer-a", 2),
                Tenant("c", "Zulu", null, 1));
            await context.SaveChangesAsync(token).ConfigureAwait(false);
            context.ChangeTracker.Clear();
            probe.Reads.Clear();
            return context;
        }
        catch
        {
            await context.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        static AppTenantInfo Tenant(string id, string name, string? issuer, int days) => new(id, "alias-" + id, name)
        {
            AdminEmail = id + "@example.invalid",
            ConnectionString = Marker + days,
            Issuer = issuer,
            ValidUpto = Expiry.AddDays(days),
            IsActive = days > 1,
        };
    }

    private static TenantService Service(TenantDbContext context) => new(
        Substitute.For<IMultiTenantStore<AppTenantInfo>>(), Options.Create(new DatabaseOptions()),
        Substitute.For<IServiceProvider>(), context, Substitute.For<ITenantProvisioningService>(),
        TimeProvider.System, Options.Create(new TenantBillingOptions()), NullLogger<TenantService>.Instance);

    private sealed class Commands : DbCommandInterceptor
    {
        public List<string> Reads { get; } = [];
        public Exception? Failure { get; set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Failure is not null)
            {
                throw Failure;
            }

            Reads.Add(string.Join(' ', command.CommandText.Replace("\"", "", StringComparison.Ordinal)
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
            return ValueTask.FromResult(result);
        }
    }
}
