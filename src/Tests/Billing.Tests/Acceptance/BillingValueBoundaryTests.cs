using System.Globalization;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Domain;

namespace GhaylStack.Billing.Tests.Acceptance;

public sealed class BillingValueBoundaryTests
{
    private static readonly Guid PlanId = new("66d56a98-4c69-4da9-b5a8-79cc0dff5cf7");
    private static readonly DateTime Start = new(2032, 5, 31, 16, 28, 45, DateTimeKind.Local);

    [Fact]
    public void CreationChecksKeyThenCurrencyBeforeNameAndBothPrices()
    {
        Assert.Throws<ArgumentNullException>("key", () => BillingPlan.Create(null!, null!, null!, -1m));
        Assert.Throws<ArgumentException>("key", () => BillingPlan.Create("\t\u3000", null!, null!, -1m));
        Assert.Throws<ArgumentNullException>("currency", () => BillingPlan.Create("k", null!, null!, -1m));
        Assert.Throws<ArgumentException>("currency", () => BillingPlan.Create("k", null!, "\u00a0", -1m));
        Assert.Throws<ArgumentNullException>("name", () => BillingPlan.Create("k", null!, "q", -1m));
        Assert.Throws<ArgumentException>("name", () => BillingPlan.Create("k", "\t", "q", -1m));

        var monthly = Assert.Throws<ArgumentOutOfRangeException>("monthlyBasePrice",
            () => BillingPlan.Create("k", "n", "q", -0.00001m, annualPrice: -1m));
        Assert.Null(monthly.ActualValue);
        Assert.StartsWith("Price cannot be negative.", monthly.Message, StringComparison.Ordinal);
        var annual = Assert.Throws<ArgumentOutOfRangeException>("annualPrice",
            () => BillingPlan.Create("k", "n", "q", 0m, annualPrice: -0.00001m));
        Assert.Null(annual.ActualValue);
        Assert.StartsWith("Annual price cannot be negative.", annual.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void LookupAndCreationShareInvariantKeysWhileOnlyCreationValidatesText()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            string suffix = new('7', 129);
            string key = " I-E\u0301" + suffix + "\t";
            string label = " I " + suffix;
            var before = DateTime.UtcNow;
            var plan = BillingPlan.Create(key: key, name: label, currency: " inr/pilot ", monthlyBasePrice: 1m);
            var after = DateTime.UtcNow;

            Assert.Equal(" i-e\u0301" + suffix + "\t", plan.Key);
            Assert.Equal(plan.Key, BillingPlan.CanonicalKey(key: key));
            Assert.Equal("", BillingPlan.CanonicalKey(""));
            Assert.Equal("\t", BillingPlan.CanonicalKey("\t"));
            Assert.Throws<NullReferenceException>(() => BillingPlan.CanonicalKey(null!));
            Assert.Equal(label, plan.Name);
            Assert.Equal(" INR/PILOT ", plan.Currency);
            Assert.Equal(7, plan.Id.Version);
            Assert.Equal(DateTimeKind.Utc, plan.CreatedAtUtc.Kind);
            Assert.InRange(plan.CreatedAtUtc, before, after);
            Assert.Null(plan.UpdatedAtUtc);
            Assert.Empty(plan.DomainEvents);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void UnrecognizedIntervalsUseTheMonthlyObjectAndYearlyFallbackIsComputedOnlyOnRead()
    {
        var plan = BillingPlan.Create("pilot", "Test", "aed", decimal.MaxValue,
            interval: (PlanInterval)72, annualPrice: 0m);
        Assert.Equal(72, (int)plan.Interval);
        Assert.Equal(1, plan.TermMonths);
        Assert.Same(plan.MonthlyBasePrice, plan.TermPrice);
        var initialYear = plan.AnnualPrice;
        Assert.Equal(Money.Zero("AED"), initialYear);

        plan.Update("Test", decimal.MaxValue, null, PlanInterval.Yearly, 0m);
        Assert.NotSame(initialYear, plan.AnnualPrice);
        Assert.Same(plan.AnnualPrice, plan.TermPrice);
        plan.Update("Test", decimal.MaxValue, null, PlanInterval.Yearly);
        Assert.Null(plan.AnnualPrice);
        Assert.Equal(12, plan.TermMonths);
        Assert.Throws<OverflowException>(() => plan.TermPrice);
        Assert.Equal(decimal.MaxValue, plan.MonthlyBasePrice.Amount);

        plan.Update("Test", 1.200037m, null, PlanInterval.Yearly);
        var computed = plan.TermPrice;
        Assert.Equal(new Money(14.400444m, "AED"), computed);
        Assert.NotSame(computed, plan.TermPrice);
    }

    [Fact]
    public void SupplyingTheCurrentViewAsReplacementIsSafeEvenForInactivePlans()
    {
        var rates = new Dictionary<QuotaResource, decimal>
        {
            [QuotaResource.Users] = -0.000012m,
            [QuotaResource.ApiCalls] = 4m
        };
        var plan = BillingPlan.Create("pilot", "Test", "aed", 3m, rates, PlanInterval.Yearly, 27m);
        var prior = plan.OverageRates;
        rates.Clear();
        Assert.Equal(new[] { QuotaResource.Users, QuotaResource.ApiCalls }, prior.Keys);
        Assert.Throws<NotSupportedException>(() =>
            Assert.IsAssignableFrom<IDictionary<QuotaResource, decimal>>(prior).Clear());
        var originalMonth = plan.MonthlyBasePrice;
        var originalYear = plan.AnnualPrice;
        plan.Deactivate();
        plan.Update(name: "Test", monthlyBasePrice: 3m, overageRates: prior,
            interval: PlanInterval.Yearly, annualPrice: 27m);
        Assert.NotSame(originalMonth, plan.MonthlyBasePrice);
        Assert.NotSame(originalYear, plan.AnnualPrice);
        Assert.Equal(prior.ToArray(), plan.OverageRates.ToArray());
        Assert.Equal(-0.000012m, plan.GetOverageRate(resource: QuotaResource.Users));
        Assert.False(plan.IsActive);
        Assert.Empty(plan.DomainEvents);
    }

    [Fact]
    public void BothFactoriesRejectTenantBeforePlanAndReportTheEmptyGuid()
    {
        Assert.Throws<ArgumentNullException>("tenantId", () => Subscription.Create(null!, Guid.Empty, Start));
        Assert.Throws<ArgumentException>("tenantId", () => Subscription.Create("\u2003", Guid.Empty, Start, null));
        var error = Assert.Throws<ArgumentOutOfRangeException>("planId",
            () => Subscription.Create("tenant", Guid.Empty, Start, Start));
        Assert.Equal(Guid.Empty, Assert.IsType<Guid>(error.ActualValue));
    }

    [Fact]
    public void EqualAndEarlierExtensionsAreNoOpsEvenAcrossDifferentDateKinds()
    {
        var tenant = " " + new string('t', 65) + "\t";
        var end = Start.AddTicks(-50);
        var before = DateTime.UtcNow;
        var term = Subscription.Create(tenantId: tenant, planId: PlanId, startUtc: Start, endUtc: end);
        var after = DateTime.UtcNow;
        Assert.Equal(7, term.Id.Version);
        Assert.Equal(tenant, term.TenantId);
        Assert.Equal(PlanId, term.PlanId);
        Assert.Equal(DateTimeKind.Utc, term.CreatedAtUtc.Kind);
        Assert.InRange(term.CreatedAtUtc, before, after);
        AssertUtcTicks(Start, term.StartUtc);
        AssertUtcTicks(end, Assert.NotNull(term.EndUtc));

        term.Extend(endUtc: DateTime.SpecifyKind(end, DateTimeKind.Unspecified));
        term.Extend(endUtc: DateTime.MinValue);
        Assert.Null(term.UpdatedAtUtc);
        AssertUtcTicks(end, Assert.NotNull(term.EndUtc));
        term.Suspend();
        term.Extend(end.AddTicks(1));
        Assert.Equal(SubscriptionStatus.Suspended, term.Status);
        AssertUtcTicks(end.AddTicks(1), Assert.NotNull(term.EndUtc));
        Assert.Empty(term.DomainEvents);
    }

    [Fact]
    public void OpenAndCancelledTermsAcceptExtensionsWithoutReactivation()
    {
        var term = Subscription.Create("pilot", PlanId, Start);
        var id = term.Id;
        var created = term.CreatedAtUtc;
        var before = DateTime.UtcNow;
        term.Extend(DateTime.MinValue);
        Assert.InRange(Assert.NotNull(term.UpdatedAtUtc), before, DateTime.UtcNow);
        AssertUtcTicks(DateTime.MinValue, Assert.NotNull(term.EndUtc));
        term.Cancel(endUtc: DateTime.MaxValue);
        term.Cancel(endUtc: Start.AddDays(-4));
        AssertUtcTicks(Start.AddDays(-4), Assert.NotNull(term.EndUtc));
        term.Extend(Start);
        var updated = Assert.NotNull(term.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, updated.Kind);
        Assert.Equal(SubscriptionStatus.Cancelled, term.Status);
        AssertUtcTicks(Start, Assert.NotNull(term.EndUtc));
        term.Extend(Start.AddTicks(-1));
        Assert.Equal(updated, term.UpdatedAtUtc);
        term.Suspend();
        Assert.Equal(SubscriptionStatus.Suspended, term.Status);
        term.Reactivate();
        AssertUtcTicks(Start, Assert.NotNull(term.EndUtc));
        Assert.Equal(id, term.Id);
        Assert.Equal(created, term.CreatedAtUtc);
        Assert.Empty(term.DomainEvents);
    }

    private static void AssertUtcTicks(DateTime input, DateTime result)
    {
        Assert.Equal(input.Ticks, result.Ticks);
        Assert.Equal(DateTimeKind.Utc, result.Kind);
    }
}
