using System.Text.Json;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Billing.Tests.Acceptance;

public sealed class BillingValuePersistenceTests
{
    private const string Tenant = " Demo-south ";
    private static readonly DateTime Start = new(2034, 1, 2, 13, 14, 15, DateTimeKind.Unspecified);

    [Fact]
    public void MoneyWritesTheStoredLabelAndReadsThroughTheCurrencyGuard()
    {
        var input = new Money(1.2300m, "OMR") { Currency = " eUr " };
        var wire = JsonSerializer.Serialize(input);
        Assert.Equal("""{"Amount":1.2300,"Currency":" eUr "}""", wire);
        var copy = JsonSerializer.Deserialize<Money>(wire);
        Assert.NotNull(copy);
        Assert.Equal(" EUR ", copy.Currency);
        Assert.Equal(decimal.GetBits(input.Amount), decimal.GetBits(copy.Amount));
        Assert.Equal(Money.Zero("USD"), JsonSerializer.Deserialize<Money>("""{"Currency":"usd"}"""));
        Assert.Throws<ArgumentNullException>("currency", () => JsonSerializer.Deserialize<Money>("{}"));
        Assert.Throws<ArgumentNullException>("currency",
            () => JsonSerializer.Deserialize<Money>("""{"Currency":null}"""));
        Assert.Throws<ArgumentException>("currency",
            () => JsonSerializer.Deserialize<Money>("""{"Currency":"  "}"""));
    }

    [Fact]
    public void DefaultPlanJsonIncludesOwnedPricesAndDerivedTermsInOrder()
    {
        var rates = new Dictionary<QuotaResource, decimal>
        {
            [QuotaResource.Users] = 0.00120m,
            [(QuotaResource)71] = -5m,
            [QuotaResource.ApiCalls] = 0m
        };
        var plan = BillingPlan.Create("test", "Sample", "qar", 2.5m, rates, PlanInterval.Yearly);
        var json = AssertEntityJson(plan, "Key", "Name", "MonthlyBasePrice", "Currency", "Interval",
            "AnnualPrice", "IsActive", "CreatedAtUtc", "UpdatedAtUtc", "OverageRates", "TermMonths", "TermPrice");
        Assert.Equal(1, json.GetProperty("Interval").GetInt32());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("AnnualPrice").ValueKind);
        Assert.Equal("""{"Users":0.00120,"71":-5,"ApiCalls":0}""", json.GetProperty("OverageRates").GetRawText());
        Assert.Equal(12, json.GetProperty("TermMonths").GetInt32());
        Assert.Equal("""{"Amount":30.0,"Currency":"QAR"}""", json.GetProperty("TermPrice").GetRawText());
    }

    [Fact]
    public void DefaultSubscriptionAndSnapshotJsonRetainUtcDatesEnumsAndSignedCounters()
    {
        var term = Subscription.Create(Tenant, Guid.CreateVersion7(), Start);
        var json = AssertEntityJson(term, "TenantId", "PlanId", "StartUtc", "EndUtc", "Status",
            "CreatedAtUtc", "UpdatedAtUtc");
        Assert.Equal("2034-01-02T13:14:15Z", json.GetProperty("StartUtc").GetString());
        Assert.Equal(JsonValueKind.Null, json.GetProperty("EndUtc").ValueKind);
        Assert.Equal(0, json.GetProperty("Status").GetInt32());

        var reading = UsageSnapshot.Capture(Tenant, 2034, 1, (QuotaResource)42, -2, -11);
        var snapshot = AssertEntityJson(reading, "TenantId", "PeriodYear", "PeriodMonth", "Resource",
            "UsedUnits", "LimitUnits", "CapturedAtUtc", "Overage");
        Assert.Equal(42, snapshot.GetProperty("Resource").GetInt32());
        Assert.Equal(-2L, snapshot.GetProperty("UsedUnits").GetInt64());
        Assert.Equal(-11L, snapshot.GetProperty("LimitUnits").GetInt64());
        Assert.Equal(9L, snapshot.GetProperty("Overage").GetInt64());
        var extreme = UsageSnapshot.Capture(Tenant, 2034, 1, QuotaResource.Users, 0, long.MinValue);
        Assert.Throws<OverflowException>(() => JsonSerializer.Serialize(extreme));
    }

    [Fact]
    public void ReloadedRateViewsFollowFieldEditsAndRemainIndependentOfReplacements()
    {
        using var db = Open();
        var rates = new Dictionary<QuotaResource, decimal> { [QuotaResource.Users] = 1m };
        var plan = BillingPlan.Create("test", "Sample", "qar", 1.2345m, rates, PlanInterval.Yearly, 0m);
        plan.Deactivate();
        db.Plans.Add(plan);
        db.SaveChanges();
        db.ChangeTracker.Clear();

        var stored = db.Plans.Single();
        Assert.NotSame(plan, stored);
        Assert.Equal(plan.Id, stored.Id);
        Assert.Equal(plan.CreatedAtUtc, stored.CreatedAtUtc);
        Assert.Equal(plan.UpdatedAtUtc, stored.UpdatedAtUtc);
        Assert.False(stored.IsActive);
        Assert.Same(stored.AnnualPrice, stored.TermPrice);
        Assert.Equal(Money.Zero("QAR"), stored.TermPrice);
        var view = stored.OverageRates;
        Assert.NotSame(view, stored.OverageRates);
        var field = db.Entry(stored).Property<Dictionary<QuotaResource, decimal>>("_overageRates");
        field.CurrentValue[QuotaResource.StorageBytes] = -0.000013m;
        Assert.Equal(-0.000013m, view[QuotaResource.StorageBytes]);

        stored.Update("New", 0m, view);
        field.CurrentValue[QuotaResource.StorageBytes] = 6m;
        Assert.Equal(-0.000013m, view[QuotaResource.StorageBytes]);
        Assert.Equal(6m, stored.GetOverageRate(QuotaResource.StorageBytes));
    }

    [Fact]
    public void ReadingRowsPreservesCancelledTermsAndDoesNotEvaluateOverflowingUsage()
    {
        using var db = Open();
        var term = Subscription.Create(Tenant, Guid.CreateVersion7(), Start);
        term.Cancel(Start.AddTicks(-1));
        var reading = UsageSnapshot.Capture(Tenant, 2034, 1, (QuotaResource)42, long.MaxValue, -1);
        db.Subscriptions.Add(term);
        db.UsageSnapshots.Add(reading);
        db.SaveChanges();
        db.ChangeTracker.Clear();

        var copy = db.Subscriptions.Single();
        Assert.NotSame(term, copy);
        Assert.Equal(term.Id, copy.Id);
        Assert.Equal(term.CreatedAtUtc, copy.CreatedAtUtc);
        Assert.Equal(term.UpdatedAtUtc, copy.UpdatedAtUtc);
        Assert.Equal(SubscriptionStatus.Cancelled, copy.Status);
        Assert.Equal(term.EndUtc, copy.EndUtc);
        Assert.Equal(Tenant, copy.TenantId);
        var sample = db.UsageSnapshots.Single();
        Assert.NotSame(reading, sample);
        Assert.Equal(reading.Id, sample.Id);
        Assert.Equal(reading.CapturedAtUtc, sample.CapturedAtUtc);
        Assert.Equal((QuotaResource)42, sample.Resource);
        Assert.Equal(long.MaxValue, sample.UsedUnits);
        Assert.Equal(-1L, sample.LimitUnits);
        Assert.Throws<OverflowException>(() => sample.Overage);
    }

    private static BillingDbContext Open() => new(new DbContextOptionsBuilder<BillingDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);

    private static JsonElement AssertEntityJson<T>(T entity, params string[] fields) where T : BaseEntity<Guid>
    {
        var json = JsonSerializer.SerializeToElement(entity);
        Assert.Equal(fields.Append("Id").Append("DomainEvents"), json.EnumerateObject().Select(field => field.Name));
        Assert.Equal(entity.Id, json.GetProperty("Id").GetGuid());
        Assert.Empty(json.GetProperty("DomainEvents").EnumerateArray());
        Assert.Throws<NotSupportedException>(() => json.Deserialize<T>());
        return json;
    }
}
