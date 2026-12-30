using System.Data;
using System.Data.Common;
using System.Text.Json;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Webhooks.Contracts.Dtos;
using GhaylStack.Modules.Webhooks.Contracts.v1.GetWebhookDeliveries;
using GhaylStack.Modules.Webhooks.Data;
using GhaylStack.Modules.Webhooks.Domain;
using GhaylStack.Modules.Webhooks.Features.v1.GetWebhookDeliveries;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace GhaylStack.Modules.Webhooks.Tests.Acceptance;

public sealed class DeliveryPageContractTests
{
    private static readonly Guid Subscription = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly DateTime Instant = new(2028, 2, 29, 19, 0, 0, DateTimeKind.Utc);
    private const string Body = """{"memo":"synthetic-omitted-content"}""";

    [Fact]
    public async Task Null_query_precedes_cancellation_and_is_reported_by_the_returned_task()
    {
        var handler = new GetWebhookDeliveriesQueryHandler(null!);
        var result = handler.Handle(null!, new CancellationToken(canceled: true));
        await Assert.ThrowsAsync<ArgumentNullException>("query", () => result.AsTask());
    }

    [Fact]
    public async Task Precancelled_requests_fail_before_using_the_context()
    {
        var handler = new GetWebhookDeliveriesQueryHandler(null!);
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await source.CancelAsync();
        var result = handler.Handle(new GetWebhookDeliveriesQuery(Subscription), source.Token);
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => result.AsTask());
        Assert.Equal(source.Token, failure.CancellationToken);
    }

    [Fact]
    public async Task Tenant_and_subscription_scope_apply_to_the_count_and_each_page_before_sorting()
    {
        var token = TestContext.Current.CancellationToken;
        var options = new DbContextOptionsBuilder<WebhookDbContext>()
            .UseInMemoryDatabase("history", new InMemoryDatabaseRoot()).Options;
        var foreignSubscription = Guid.NewGuid();
        await using var alpha = Context("alpha", options);
        await using var beta = Context("beta", options);
        var old = Add(alpha, Subscription, "old", Instant.AddMinutes(-1), 1, 200, true, null);
        var failed = Add(alpha, Subscription, "failed", Instant, 3, 503, false, "إعادة المحاولة");
        var succeeded = Add(alpha, Subscription, "ok", Instant, 2, 204, true, null);
        Add(alpha, Guid.NewGuid(), "other", Instant.AddHours(1), 1, 400, false, "other");
        var foreign = Add(beta, Subscription, "foreign", Instant.AddHours(2), 1, 200, true, null);
        Add(beta, foreignSubscription, "foreign-only", Instant, 1, 200, true, null);
        await alpha.SaveChangesAsync(token);
        await beta.SaveChangesAsync(token);
        alpha.ChangeTracker.Clear();
        beta.ChangeTracker.Clear();

        var handler = new GetWebhookDeliveriesQueryHandler(alpha);
        var first = await handler.Handle(new GetWebhookDeliveriesQuery(Subscription, 1, 2), token);
        Assert.Equal(3L, first.TotalCount);
        Assert.Equal(1, first.PageNumber);
        Assert.Equal(2, first.PageSize);
        Assert.Equal(2, first.TotalPages);
        var tied = new[] { failed, succeeded }.OrderByDescending(row => row.Id).ToArray();
        Assert.Collection(first.Items, dto => Match(tied[0], dto), dto => Match(tied[1], dto));
        Assert.DoesNotContain("synthetic-omitted-content", JsonSerializer.Serialize(first), StringComparison.Ordinal);

        var last = await handler.Handle(new GetWebhookDeliveriesQuery(Subscription, 2, 2), token);
        Assert.Equal(3L, last.TotalCount);
        Assert.Equal(2, last.PageNumber);
        Assert.Equal(2, last.TotalPages);
        Match(old, Assert.Single(last.Items));
        foreach (var number in new[] { 3, int.MaxValue })
        {
            var pastEnd = await handler.Handle(new GetWebhookDeliveriesQuery(Subscription, number, 2), token);
            Assert.Empty(pastEnd.Items);
            Assert.Equal(number, pastEnd.PageNumber);
            Assert.Equal(2, pastEnd.PageSize);
            Assert.Equal(3L, pastEnd.TotalCount);
            Assert.Equal(2, pastEnd.TotalPages);
        }

        foreach (var id in new[] { foreignSubscription, Guid.NewGuid(), Guid.Empty })
        {
            var empty = await handler.Handle(new GetWebhookDeliveriesQuery(id), token);
            Assert.Empty(empty.Items);
            Assert.Equal(0L, empty.TotalCount);
            Assert.Equal(0, empty.TotalPages);
            Assert.Equal(1, empty.PageNumber);
            Assert.Equal(10, empty.PageSize);
        }

        var reverse = await new GetWebhookDeliveriesQueryHandler(beta)
            .Handle(new GetWebhookDeliveriesQuery(Subscription), token);
        Assert.Equal(1L, reverse.TotalCount);
        Match(foreign, Assert.Single(reverse.Items));
        Assert.Empty(alpha.ChangeTracker.Entries());
        Assert.Empty(beta.ChangeTracker.Entries());
    }

    [Fact]
    public async Task PostgreSql_translation_filters_both_reads_and_selects_only_summary_fields()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var probe = new Commands(13, (_, token) => Assert.Equal(source.Token, token));
        await using var context = OfflineContext(probe);
        var handler = new GetWebhookDeliveriesQueryHandler(context);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(
            () => handler.Handle(new GetWebhookDeliveriesQuery(Subscription, 3, 4), source.Token).AsTask());
        Assert.Same(probe.Failure, failure);
        Assert.Collection(probe.Reads,
            count => Assert.Contains("COUNT(", count, StringComparison.OrdinalIgnoreCase),
            page =>
            {
                var fields = page.Split(" FROM ", StringSplitOptions.None)[0]["SELECT ".Length..]
                    .Split(',', StringSplitOptions.TrimEntries).Select(column => column.Split('.')[^1]);
                string[] expected = ["Id", "SubscriptionId", "EventType", "HttpStatusCode", "Success",
                    "AttemptCount", "AttemptedAtUtc", "ErrorMessage"];
                Assert.Equal(expected.Order(StringComparer.Ordinal), fields.Order(StringComparer.Ordinal));
                Assert.Matches(@"ORDER BY \w+\.AttemptedAtUtc DESC, \w+\.Id DESC LIMIT \S+ OFFSET \S+", page);
            });
        Assert.All(probe.Reads, sql =>
        {
            var predicates = sql.Split(" WHERE ", StringSplitOptions.None)[1];
            Assert.Contains("TenantId", predicates, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("SubscriptionId", predicates, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PayloadJson", sql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(" JOIN ", sql, StringComparison.OrdinalIgnoreCase);
        });
        Assert.All(probe.Parameters, values => Assert.Contains(Subscription, values));
        Assert.Contains(4, probe.Parameters[1]);
        Assert.Contains(8, probe.Parameters[1]);
    }

    [Theory]
    [InlineData(0L, 1, 10, 0)]
    [InlineData(4L, 3, 2, 2)]
    [InlineData(1_000L, 100, 101, 10)]
    [InlineData(9L, int.MaxValue, 100, 1)]
    [InlineData(10_000_000_000L, 1_073_741_825, 4, int.MaxValue)]
    public async Task Empty_and_unrepresentable_offsets_stop_after_the_long_count(
        long count, int number, int size, int pages)
    {
        var probe = new Commands(count);
        await using var context = OfflineContext(probe);
        var page = await new GetWebhookDeliveriesQueryHandler(context).Handle(
            new GetWebhookDeliveriesQuery(Subscription, number, size), TestContext.Current.CancellationToken);
        Assert.Empty(page.Items);
        Assert.Equal(number, page.PageNumber);
        Assert.Equal(size, page.PageSize);
        Assert.Equal(count, page.TotalCount);
        Assert.Equal(pages, page.TotalPages);
        Assert.Contains("COUNT(", Assert.Single(probe.Reads), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_count_failure_is_propagated_without_retrying_or_reading_items()
    {
        var failure = new InvalidOperationException("Synthetic count failure");
        var probe = new Commands(10, (_, _) => throw failure);
        await using var context = OfflineContext(probe);
        var handler = new GetWebhookDeliveriesQueryHandler(context);
        var result = handler.Handle(new GetWebhookDeliveriesQuery(Subscription), TestContext.Current.CancellationToken);
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => result.AsTask()));
        Assert.Contains("COUNT(", Assert.Single(probe.Reads), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Direct_zero_size_request_propagates_the_paging_fault_after_counting()
    {
        var probe = new Commands(5);
        await using var context = OfflineContext(probe);
        var handler = new GetWebhookDeliveriesQueryHandler(context);
        var result = handler.Handle(new GetWebhookDeliveriesQuery(Subscription, 1, 0), TestContext.Current.CancellationToken);
        await Assert.ThrowsAsync<DivideByZeroException>(() => result.AsTask());
        Assert.Single(probe.Reads);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Cancellation_during_a_provider_read_is_returned_to_the_original_caller(int cancelAt)
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var probe = new Commands(11, (index, token) =>
        {
            Assert.Equal(source.Token, token);
            if (index == cancelAt)
            {
                source.Cancel();
                token.ThrowIfCancellationRequested();
            }
        });
        await using var context = OfflineContext(probe);
        var handler = new GetWebhookDeliveriesQueryHandler(context);
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => handler.Handle(new GetWebhookDeliveriesQuery(Subscription), source.Token).AsTask());
        Assert.Equal(source.Token, failure.CancellationToken);
        Assert.Equal(cancelAt, probe.Reads.Count);
    }

    private static void Match(WebhookDelivery expected, WebhookDeliveryDto actual)
    {
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.SubscriptionId, actual.SubscriptionId);
        Assert.Equal(expected.EventType, actual.EventType);
        Assert.Equal(expected.HttpStatusCode, actual.HttpStatusCode);
        Assert.Equal(expected.Success, actual.Success);
        Assert.Equal(expected.AttemptCount, actual.AttemptCount);
        Assert.Equal(expected.AttemptedAtUtc, actual.AttemptedAtUtc);
        Assert.Equal(expected.ErrorMessage, actual.ErrorMessage);
    }

    private static WebhookDelivery Add(WebhookDbContext context, Guid subscription, string name, DateTime instant,
        int attempt, int status, bool success, string? error)
    {
        var row = WebhookDelivery.Create(subscription, name, Body, attempt);
        row.RecordResult(status, success, error);
        context.Deliveries.Add(row);
        context.Entry(row).Property(item => item.AttemptedAtUtc).CurrentValue = instant;
        return row;
    }

    private static WebhookDbContext Context(string id, DbContextOptions<WebhookDbContext> options)
    {
        var tenant = new AppTenantInfo(id, id, id);
        var scope = new MultiTenantContext<AppTenantInfo>(tenant);
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(scope);
        ((IMultiTenantContextAccessor)accessor).MultiTenantContext.Returns(scope);
        var environment = Substitute.For<IHostEnvironment>();
        environment.EnvironmentName.Returns(Environments.Development);
        return new WebhookDbContext(accessor, options, Options.Create(new DatabaseOptions()), environment);
    }

    // Let Npgsql translate the real handler, but never open a socket or execute SQL.
    private static WebhookDbContext OfflineContext(Commands probe) => Context("alpha",
        new DbContextOptionsBuilder<WebhookDbContext>().UseNpgsql()
            .AddInterceptors(new OfflineConnection(), probe).Options);

    private sealed class OfflineConnection : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
            => throw new InvalidOperationException("Unexpected synchronous connection attempt");

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection, ConnectionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
            => ValueTask.FromResult(InterceptionResult.Suppress());
    }

    private sealed class Commands(long count, Action<int, CancellationToken>? beforeRead = null) : DbCommandInterceptor
    {
        public List<string> Reads { get; } = [];
        public List<object?[]> Parameters { get; } = [];
        public InvalidOperationException Failure { get; } = new("Synthetic item read failure");

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Reads.Add(string.Join(' ', command.CommandText.Replace("\"", "", StringComparison.Ordinal)
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
            Parameters.Add(command.Parameters.Cast<DbParameter>().Select(parameter => parameter.Value).ToArray());
            beforeRead?.Invoke(Reads.Count, cancellationToken);
            if (Reads.Count > 1)
            {
                throw Failure;
            }

            using var table = new DataTable();
            table.Columns.Add("count", typeof(long));
            table.Rows.Add(count);
            return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(table.CreateDataReader()));
        }
    }
}
