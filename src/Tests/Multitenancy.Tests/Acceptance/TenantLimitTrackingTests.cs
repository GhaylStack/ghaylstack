using System.Text.Json;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Multitenancy.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Xunit;
using Limits = System.Collections.Generic.Dictionary<GhaylStack.Framework.Shared.Quota.QuotaResource, long>;

namespace GhaylStack.Modules.Multitenancy.Tests.Acceptance;

public sealed class TenantLimitTrackingTests
{
    [Fact]
    public void Quota_comparison_observes_order_and_keeps_snapshot_state_separate()
    {
        using var db = new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql().Options);
        var property = db.Model.FindEntityType(typeof(AppTenantInfo))!.FindProperty(nameof(AppTenantInfo.QuotaLimits))!;
        var tracker = Assert.IsAssignableFrom<ValueComparer<Limits>>(property.GetValueComparer());
        var map = new Limits { [QuotaResource.Users] = 0, [QuotaResource.StorageBytes] = long.MaxValue };
        var saved = Assert.IsType<Limits>(tracker.Snapshot(map));

        Assert.True(tracker.Equals(null, null));
        Assert.False(tracker.Equals(map, null));
        Assert.False(tracker.Equals(null, map));
        Assert.True(tracker.Equals(new Limits(), new Limits()));
        Assert.True(tracker.Equals(map, saved));
        Assert.Equal(tracker.GetHashCode(map), tracker.GetHashCode(saved));
        Assert.False(tracker.Equals(saved, new Limits(map.Reverse())));
        Assert.NotSame(map, saved);

        map[QuotaResource.Users] = 2;
        Assert.False(tracker.Equals(saved, map));
        Assert.Equal(0L, saved[QuotaResource.Users]);
        map.Remove(QuotaResource.StorageBytes);
        Assert.Equal(long.MaxValue, saved[QuotaResource.StorageBytes]);
        Assert.False(tracker.Equals(saved, map));
        var samples = Enumerable.Range(1, 12).Select(n =>
            new Limits { [QuotaResource.Users] = n, [QuotaResource.ApiCalls] = 2L * n }).ToList();
        Assert.Contains(samples, item => tracker.GetHashCode(item) != tracker.GetHashCode(new Limits(item.Reverse())));
        Assert.Contains(samples, item => tracker.GetHashCode(item) != tracker.GetHashCode(new Limits(item) { [QuotaResource.Users] = 0 }));
        Assert.Contains(samples, item => tracker.GetHashCode(item) != tracker.GetHashCode(new Limits
        {
            [QuotaResource.StorageBytes] = item[QuotaResource.Users],
            [QuotaResource.ApiCalls] = item[QuotaResource.ApiCalls]
        }));
    }

    [Fact]
    public void Catalog_json_contract_keeps_column_type_and_blank_value_rules()
    {
        using var db = new TenantDbContext(new DbContextOptionsBuilder<TenantDbContext>().UseNpgsql().Options);
        var model = db.Model.FindEntityType(typeof(AppTenantInfo))!;
        var column = model.FindProperty(nameof(AppTenantInfo.QuotaLimits))!;
        Assert.Equal("tenant", model.GetSchema());
        Assert.Equal("Tenants", model.GetTableName());
        Assert.Equal(64, model.FindProperty(nameof(AppTenantInfo.Plan))!.GetMaxLength());
        Assert.Equal("jsonb", column.GetColumnType());
        var converter = column.GetValueConverter()!;
        foreach (var input in new[] { string.Empty, " \t ", "null", "{}" })
        {
            var empty = Assert.IsType<Limits>(converter.ConvertFromProvider(input));
            Assert.Empty(empty);
            Assert.NotSame(empty, converter.ConvertFromProvider(input));
        }
        Assert.ThrowsAny<JsonException>(() => converter.ConvertFromProvider("{"));
    }

    [Fact]
    public async Task Editing_and_reordering_a_loaded_limit_map_do_not_affect_another_tenant()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new DbContextOptionsBuilder<TenantDbContext>().UseSqlite("Data Source=:memory:").Options;
        await using var catalog = new TenantDbContext(options);
        await catalog.Database.OpenConnectionAsync(ct);
        await catalog.Database.EnsureCreatedAsync(ct);
        var original = new Limits { [QuotaResource.StorageBytes] = long.MaxValue, [QuotaResource.Users] = 0 };
        var rows = catalog.Set<AppTenantInfo>();
        rows.Add(new AppTenantInfo("one", "one", "First") { QuotaLimits = new Limits(original) });
        rows.Add(new AppTenantInfo("two", "two", "Second") { QuotaLimits = new Limits(original) });
        await catalog.SaveChangesAsync(ct);
        catalog.ChangeTracker.Clear();

        var tenants = await rows.OrderBy(t => t.Id).ToListAsync(ct);
        var first = tenants[0];
        var second = tenants[1];
        var expected = first.QuotaLimits.Reverse().ToArray();
        first.QuotaLimits = new Limits(expected);
        Assert.Equal(1, await catalog.SaveChangesAsync(ct));
        Assert.Equal(EntityState.Unchanged, catalog.Entry(second).State);

        catalog.ChangeTracker.Clear();
        var reloaded = await rows.SingleAsync(t => t.Id == "one", ct);
        Assert.Equal(expected, reloaded.QuotaLimits.ToArray());
        reloaded.QuotaLimits[QuotaResource.Users] = 42;
        reloaded.QuotaLimits.Remove(QuotaResource.StorageBytes);
        Assert.Equal(1, await catalog.SaveChangesAsync(ct));
        catalog.ChangeTracker.Clear();
        var active = await rows.SingleAsync(t => t.Id == "one", ct);
        var other = await rows.SingleAsync(t => t.Id == "two", ct);
        Assert.Single(active.QuotaLimits);
        Assert.Equal(42L, active.QuotaLimits[QuotaResource.Users]);
        Assert.Equal(original.ToArray(), other.QuotaLimits.ToArray());
    }
}
