using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Auditing;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Contracts.Dtos;
using GhaylStack.Modules.Auditing.Contracts.v1.GetExceptionAudits;
using GhaylStack.Modules.Auditing.Features.v1.GetExceptionAudits;
using GhaylStack.Modules.Auditing.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace GhaylStack.Modules.Auditing.Tests.Acceptance;

// These are EF InMemory observations. In particular, malformed JSON handling is provider-specific.
public sealed class AuditQueryTests
{
    private const string TypePrefix = "demo_fault%";
    private const string RoutePrefix = "/v1/part_3%";
    private const string Local = "summary-local";
    private const string Foreign = "summary-foreign";
    private static readonly DateTime Origin = new(2025, 3, 2, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task LiteralPrefixesAndExactAreaWorkIndividuallyAndTogetherWithinOneTenant()
    {
        var store = new SummaryStore();
        await store.SeedAsync(Local,
        [
            Row(1),
            Row(2, Document(area: "ApiGateway")),
            Row(3, Document(type: "BeforeDemo_Fault%Detail")),
            Row(4, Document(type: "DemoXFault%Detail")),
            Row(5, Document(type: "Demo_FaultDetail")),
            Row(6, Document(route: "/prefix/V1/part_3%/more")),
            Row(7, Document(route: "/V1/partX3%/more")),
            Row(8, Document(route: "/V1/part_3/more")),
            Row(9, severity: AuditSeverity.Warning),
            Row(10, family: AuditEventType.Activity),
        ]);
        await store.SeedAsync(Foreign, [Row(11)]);

        using var reader = store.Open(Local);
        await AssertRowsAsync(reader, new()
        {
            Area = ExceptionArea.Api,
            ExceptionType = TypePrefix,
            RouteOrLocation = RoutePrefix,
            Severity = AuditSeverity.Error,
        }, [1]);
        await AssertRowsAsync(reader, new() { Area = ExceptionArea.Api }, [9, 8, 7, 6, 5, 4, 3, 1]);
        await AssertRowsAsync(reader, new() { ExceptionType = TypePrefix }, [9, 8, 7, 6, 2, 1]);
        await AssertRowsAsync(reader, new() { RouteOrLocation = RoutePrefix }, [9, 5, 4, 3, 2, 1]);
        await AssertRowsAsync(reader, new() { Severity = AuditSeverity.Error }, [8, 7, 6, 5, 4, 3, 2, 1]);
    }

    [Theory]
    [InlineData("area", "Api")]
    [InlineData("exceptionType", "Demo_Fault%Detail")]
    [InlineData("routeOrLocation", "/V1/part_3%/more")]
    public async Task OnlyTopLevelStringPropertiesWithTheExactKeyCanSatisfyAnActiveFilter(string key, string value)
    {
        ArgumentNullException.ThrowIfNull(key);
        var store = new SummaryStore();
        var valid = JsonSerializer.Serialize(new Dictionary<string, string> { [key] = value });
        await store.SeedAsync(Local,
        [
            Row(1, "{"),
            Row(2, $"[{valid}]"),
            Row(3, $"{{\"nested\":{valid}}}"),
            Row(4, JsonSerializer.Serialize(new Dictionary<string, string> { [key.ToUpperInvariant()] = value })),
            Row(5, "{}"),
            Row(6, JsonSerializer.Serialize(new Dictionary<string, int> { [key] = 9 })),
            Row(7, valid),
            Row(8, "null"),
        ]);
        using var reader = store.Open(Local);
        var query = key switch
        {
            "area" => new GetExceptionAuditsQuery { Area = ExceptionArea.Api },
            "exceptionType" => new GetExceptionAuditsQuery { ExceptionType = TypePrefix },
            _ => new GetExceptionAuditsQuery { RouteOrLocation = RoutePrefix },
        };
        await AssertRowsAsync(reader, query, [7]);
        await AssertRowsAsync(reader, new()
        {
            Area = ExceptionArea.None,
            ExceptionType = " \t",
            RouteOrLocation = "\r\n ",
        }, [8, 7, 6, 5, 4, 3, 2, 1]);
        await AssertRowsAsync(reader, new(), [8, 7, 6, 5, 4, 3, 2, 1]);
    }

    [Fact]
    public async Task NonblankPrefixesRetainLeadingAndTrailingSpaces()
    {
        var store = new SummaryStore();
        await store.SeedAsync(Local,
        [
            Row(1, Document(type: " Demo detail", route: " /v1 detail")),
            Row(2, Document(type: "Demo detail", route: "/v1 detail")),
            Row(3, Document(type: " DemoDetail", route: " /v1Detail")),
        ]);
        using var reader = store.Open(Local);
        await AssertRowsAsync(reader, new() { ExceptionType = " Demo " }, [1]);
        await AssertRowsAsync(reader, new() { RouteOrLocation = " /v1 " }, [1]);
    }

    [Fact]
    public async Task InclusiveOccurrenceBoundsPreserveBothEndpointSummariesAndTheirMetadata()
    {
        var store = new SummaryStore();
        var lower = Row(2, severity: AuditSeverity.Warning);
        var upper = Row(4, severity: AuditSeverity.Critical);
        await store.SeedAsync(Local, [Row(1), lower, Row(3, family: AuditEventType.Security), upper, Row(5)]);
        using var reader = store.Open(Local);
        var results = await ReadAsync(reader, new() { FromUtc = lower.OccurredAtUtc, ToUtc = upper.OccurredAtUtc });
        Assert.Collection(results, row => AssertSummary(upper, row), row => AssertSummary(lower, row));
    }

    [Fact]
    public async Task PagingFollowsFilteringAndDescendingOccurrenceOrderAtEveryTakeBoundary()
    {
        var store = new SummaryStore();
        const int count = 207;
        var rows = new List<AuditRecord>(2 * count);
        for (int i = 1; i <= count; i++)
        {
            rows.Add(Row(2 * i));
            rows.Add(Row((2 * i) + 1, Document(area: "Worker")));
        }

        await store.SeedAsync(Local, rows);
        using var reader = store.Open(Local);
        var ordered = Enumerable.Range(1, count).Reverse().Select(i => 2 * i).ToArray();
        await AssertRowsAsync(reader, new() { Area = ExceptionArea.Api, Skip = -2, Take = 1 }, ordered[..1]);
        await AssertRowsAsync(reader, new() { Area = ExceptionArea.Api, Skip = 3, Take = 200 }, ordered[3..203]);
        await AssertRowsAsync(reader, new() { Area = ExceptionArea.Api }, ordered[..50]);
        foreach (int take in new[] { 0, -1, 201 })
        {
            await AssertRowsAsync(reader, new() { Area = ExceptionArea.Api, Skip = 2, Take = take }, ordered[2..52]);
        }

        await AssertRowsAsync(reader, new() { Area = ExceptionArea.Api, Skip = count + 1 }, []);
    }

    [Fact]
    public async Task NullQueryAndPrecancelledReadFailAtThePublicBoundary()
    {
        var store = new SummaryStore();
        using var reader = store.Open(Local);
        var handler = new GetExceptionAuditsQueryHandler(reader);
        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
        {
            _ = await handler.Handle(null!, TestContext.Current.CancellationToken);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            _ = await handler.Handle(new GetExceptionAuditsQuery(), new CancellationToken(canceled: true));
        });
    }

    private static void AssertSummary(AuditRecord source, AuditSummaryDto result)
    {
        Assert.Equal(source.Id, result.Id);
        Assert.Equal(source.OccurredAtUtc, result.OccurredAtUtc);
        Assert.Equal((AuditEventType)source.EventType, result.EventType);
        Assert.Equal((AuditSeverity)source.Severity, result.Severity);
        Assert.Equal(Local, result.TenantId);
        Assert.Equal(source.UserId, result.UserId);
        Assert.Equal(source.UserName, result.UserName);
        Assert.Equal(source.TraceId, result.TraceId);
        Assert.Equal(source.CorrelationId, result.CorrelationId);
        Assert.Equal(source.RequestId, result.RequestId);
        Assert.Equal(source.Source, result.Source);
        Assert.Equal((AuditTag)source.Tags, result.Tags);
    }

    private static async Task AssertRowsAsync(AuditDbContext reader, GetExceptionAuditsQuery query, int[] expected)
    {
        var results = await ReadAsync(reader, query);
        Assert.Equal(expected.Select(Id), results.Select(row => row.Id));
    }

    private static async Task<IReadOnlyList<AuditSummaryDto>> ReadAsync(AuditDbContext reader, GetExceptionAuditsQuery query)
    {
        var results = await new GetExceptionAuditsQueryHandler(reader).Handle(query, TestContext.Current.CancellationToken);
        Assert.Empty(reader.ChangeTracker.Entries());
        return results;
    }

    private static Guid Id(int index) => new(index, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1);

    private static string Document(
        string area = "aPi",
        string type = "Demo_Fault%Detail",
        string route = "/V1/part_3%/more") =>
        JsonSerializer.Serialize(new { area, exceptionType = type, routeOrLocation = route });

    private static AuditRecord Row(
        int index,
        string? payload = null,
        AuditSeverity severity = AuditSeverity.Error,
        AuditEventType family = AuditEventType.Exception) => new()
    {
        Id = Id(index),
        OccurredAtUtc = Origin.AddMinutes(index),
        ReceivedAtUtc = Origin.AddDays(1).AddMinutes(-index),
        EventType = (int)family,
        Severity = (byte)severity,
        Tags = (long)(AuditTag.PiiMasked | AuditTag.RetainedLong),
        UserId = $"user-{index}",
        UserName = $"name-{index}",
        TraceId = $"trace-{index}",
        SpanId = $"span-{index}",
        CorrelationId = $"correlation-{index}",
        RequestId = $"request-{index}",
        Source = $"api.summary.{index}",
        PayloadJson = payload ?? Document(),
    };

    private sealed class SummaryStore
    {
        private readonly DbContextOptions<AuditDbContext> options = new DbContextOptionsBuilder<AuditDbContext>()
            .UseInMemoryDatabase("exception-summaries", new InMemoryDatabaseRoot()).Options;

        internal AuditDbContext Open(string tenant) =>
            new(new AuditQueryTenant(new AppTenantInfo(tenant, tenant)), options, Options.Create(new DatabaseOptions()), new LocalHost());

        internal async Task SeedAsync(string tenant, IEnumerable<AuditRecord> rows)
        {
            using var writer = Open(tenant);
            foreach (var row in rows)
            {
                row.TenantId = tenant;
                writer.AuditRecords.Add(row);
            }

            await writer.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
    }

    private sealed class LocalHost : IHostEnvironment
    {
        public string ApplicationName { get; set; } = "AuditSummaryTests";
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

internal sealed class AuditQueryTenant(AppTenantInfo tenant, bool retainPrior = false)
    : IMultiTenantContextAccessor<AppTenantInfo>, IMultiTenantContextSetter
{
    private readonly IMultiTenantContext<AppTenantInfo> original = new MultiTenantContext<AppTenantInfo>(tenant);
    private IMultiTenantContext<AppTenantInfo>? selected;

    internal IMultiTenantContext<AppTenantInfo> Effective => retainPrior ? original : selected ?? original;
    IMultiTenantContext<AppTenantInfo> IMultiTenantContextAccessor<AppTenantInfo>.MultiTenantContext => Effective;
    internal bool Restored => ReferenceEquals(selected, original);
    internal List<string?> Selections { get; } = [];

    public IMultiTenantContext MultiTenantContext
    {
        get => Effective;
        set
        {
            selected = (IMultiTenantContext<AppTenantInfo>)value;
            Selections.Add(selected.TenantInfo?.Id);
        }
    }
}
