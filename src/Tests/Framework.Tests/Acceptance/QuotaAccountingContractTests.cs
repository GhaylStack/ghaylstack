using System.Text.Json;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Framework.Tests.Acceptance;

public sealed class QuotaAccountingContractTests
{
    private const string TenantId = "tenant-a";

    [Fact]
    public async Task Disabled_service_ignores_cancellation_and_records_no_usage()
    {
        using var config = new ConfigurationManager { ["QuotaOptions:Enabled"] = "false" };
        using var root = new ServiceCollection().AddGhaylQuotas(config).BuildServiceProvider();
        using var scope = root.CreateScope();
        var quota = scope.ServiceProvider.GetRequiredService<IQuotaService>();
        var canceled = new CancellationToken(canceled: true);
        const QuotaResource resource = QuotaResource.ActiveFeatureFlags;
        var expected = new QuotaCheckResult(true, resource, 0, long.MaxValue, null);

        Assert.Equal(expected, await quota.CheckAsync(" ", resource, long.MaxValue, canceled));
        Assert.Equal(expected, await quota.CheckAndRecordAsync(TenantId, resource, long.MinValue, canceled));
        Assert.Equal(0L, await quota.RecordAsync(TenantId, QuotaResource.ApiCalls, 17, canceled));
        Assert.Equal(0L, await quota.GetCurrentAsync(TenantId, QuotaResource.ApiCalls, canceled));
        Assert.Equal(0L, await quota.GetForPeriodAsync(TenantId, QuotaResource.ApiCalls, 2030, 6, canceled));
    }

    [Theory]
    [InlineData(1999, 13, "year", 1999)]
    [InlineData(2000, 13, "month", 13)]
    public void Disabled_period_validation_is_synchronous_even_for_a_canceled_gauge_query(
        int year, int month, string parameter, int value)
    {
        var service = new NoopQuotaService();
        var canceled = new CancellationToken(canceled: true);
        var error = Assert.Throws<ArgumentOutOfRangeException>(parameter, () =>
        {
            _ = service.GetForPeriodAsync(" ", QuotaResource.Users, year, month, canceled).AsTask();
        });
        Assert.Equal(value, Assert.IsType<int>(error.ActualValue));
    }

    [Theory]
    [InlineData(long.MaxValue, 1L)]
    [InlineData(long.MinValue, -1L)]
    public async Task Unlimited_storage_keeps_the_exact_balance_on_overflow(long balance, long adjustment)
    {
        using var config = new ConfigurationManager();
        using var root = new ServiceCollection().AddGhaylQuotas(config).BuildServiceProvider();
        using var scope = root.CreateScope();
        var quota = scope.ServiceProvider.GetRequiredService<IQuotaService>();
        var ct = TestContext.Current.CancellationToken;
        const QuotaResource storage = QuotaResource.StorageBytes;
        var expected = new QuotaCheckResult(true, storage, balance, long.MaxValue, null);

        Assert.Equal(expected, await quota.CheckAndRecordAsync(TenantId, storage, balance, ct));
        await Assert.ThrowsAsync<OverflowException>(async () =>
        {
            await quota.CheckAsync(TenantId, storage, adjustment, ct);
        });
        await Assert.ThrowsAsync<OverflowException>(async () =>
        {
            await quota.CheckAndRecordAsync(TenantId, storage, adjustment, ct);
        });
        Assert.Equal(expected, await quota.CheckAsync(TenantId, storage, 0, ct));
        Assert.Equal(0L, await quota.GetCurrentAsync("tenant-b", storage, ct));
    }

    [Fact]
    public async Task Finite_limit_denies_an_unrepresentable_charge_and_accepts_the_exact_limit_after_correction()
    {
        const long limit = long.MaxValue - 1;
        const QuotaResource calls = QuotaResource.ApiCalls;
        var info = new AppTenantInfo(TenantId, "alpha") { QuotaLimits = { [calls] = limit } };
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(info));
        var clock = Substitute.For<TimeProvider>();
        clock.GetUtcNow().Returns(new DateTimeOffset(2030, 6, 7, 0, 0, 0, TimeSpan.Zero));
        using var config = new ConfigurationManager();
        var services = new ServiceCollection();
        services.AddSingleton(accessor);
        services.AddSingleton(clock);
        services.AddScoped<IMiddlewareFactory, MiddlewareFactory>();
        services.AddGhaylQuotas(config);
        using var root = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var setup = root.CreateScope();
        var quota = setup.ServiceProvider.GetRequiredService<IQuotaService>();
        var ct = TestContext.Current.CancellationToken;
        var app = new ApplicationBuilder(root);
        app.UseGhaylQuotas().Run(static http =>
        {
            http.Response.StatusCode = StatusCodes.Status204NoContent;
            return Task.CompletedTask;
        });
        var pipeline = app.Build();

        // An adjustment can put usage above the plan before the next HTTP request.
        Assert.Equal(long.MaxValue, await quota.RecordAsync(TenantId, calls, long.MaxValue, ct));
        using var first = root.CreateScope();
        using var body = new MemoryStream();
        var denied = new DefaultHttpContext { RequestServices = first.ServiceProvider, RequestAborted = ct };
        denied.Request.Path = "/orders";
        denied.Response.Body = body;
        await pipeline(denied);
        Assert.Equal(StatusCodes.Status429TooManyRequests, denied.Response.StatusCode);
        using var problem = JsonDocument.Parse(body.ToArray());
        Assert.Equal(long.MaxValue, problem.RootElement.GetProperty("currentUsage").GetInt64());
        Assert.Equal(limit, problem.RootElement.GetProperty("limit").GetInt64());
        Assert.Equal(long.MaxValue, await quota.GetCurrentAsync(TenantId, calls, ct));

        Assert.Equal(limit - 1, await quota.RecordAsync(TenantId, calls, -2, ct));
        using var second = root.CreateScope();
        var admitted = new DefaultHttpContext { RequestServices = second.ServiceProvider, RequestAborted = ct };
        admitted.Request.Path = "/orders";
        await pipeline(admitted);
        Assert.Equal(StatusCodes.Status204NoContent, admitted.Response.StatusCode);
        Assert.Equal(limit, await quota.GetForPeriodAsync(TenantId, calls, 2030, 6, ct));
    }
}
