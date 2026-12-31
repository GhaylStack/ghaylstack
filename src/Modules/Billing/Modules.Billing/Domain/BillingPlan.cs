#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Billing.Contracts;

namespace GhaylStack.Modules.Billing.Domain;

public sealed class BillingPlan : BaseEntity<Guid>, IGlobalEntity
{
    private Dictionary<QuotaResource, decimal> _overageRates = new();

    private BillingPlan() { }

    public string Key { get; private set; } = null!;
    public string Name { get; private set; } = null!;
    public Money MonthlyBasePrice { get; private set; } = null!;
    public string Currency => MonthlyBasePrice.Currency;
    public PlanInterval Interval { get; private set; }
    public Money? AnnualPrice { get; private set; }
    public bool IsActive { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? UpdatedAtUtc { get; private set; }

    public IReadOnlyDictionary<QuotaResource, decimal> OverageRates =>
        new ReadOnlyDictionary<QuotaResource, decimal>(_overageRates);

    public int TermMonths => Interval == PlanInterval.Yearly ? 12 : 1;

    public Money TermPrice => Interval == PlanInterval.Yearly
        ? AnnualPrice ?? MonthlyBasePrice * TermMonths
        : MonthlyBasePrice;

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Globalization", "CA1308",
        Justification = "Plan lookups require invariant lowercase for compatibility with persisted plan keys.")]
    internal static string CanonicalKey(string key) => key.ToLowerInvariant();

    public static BillingPlan Create(
        string key,
        string name,
        string currency,
        decimal monthlyBasePrice,
        IReadOnlyDictionary<QuotaResource, decimal>? overageRates = null,
        PlanInterval interval = PlanInterval.Monthly,
        decimal? annualPrice = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        var terms = PrepareTerms(name, currency, monthlyBasePrice, overageRates, interval, annualPrice);
        var plan = new BillingPlan
        {
            Id = Guid.CreateVersion7(),
            Key = CanonicalKey(key),
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        plan.Adopt(terms);
        return plan;
    }

    public void Update(
        string name,
        decimal monthlyBasePrice,
        IReadOnlyDictionary<QuotaResource, decimal>? overageRates,
        PlanInterval interval = PlanInterval.Monthly,
        decimal? annualPrice = null)
    {
        var terms = PrepareTerms(name, Currency, monthlyBasePrice, overageRates, interval, annualPrice);
        Adopt(terms);
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void Deactivate()
    {
        IsActive = false;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public decimal GetOverageRate(QuotaResource resource) =>
        _overageRates.TryGetValue(resource, out var rate) ? rate : 0m;

    // Only a complete, independently owned set of terms can replace the current one.
    private readonly record struct Terms(
        string Name,
        Money Monthly,
        Money? Annual,
        PlanInterval Interval,
        Dictionary<QuotaResource, decimal> Rates);

    private static Terms PrepareTerms(
        string name,
        string currency,
        decimal monthlyBasePrice,
        IReadOnlyDictionary<QuotaResource, decimal>? overageRates,
        PlanInterval interval,
        decimal? annualPrice)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (monthlyBasePrice < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(monthlyBasePrice), "Price cannot be negative.");
        }

        if (annualPrice is < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(annualPrice), "Annual price cannot be negative.");
        }

        var rates = new Dictionary<QuotaResource, decimal>();
        if (overageRates is not null)
        {
            foreach (var (resource, rate) in overageRates)
            {
                rates.Add(resource, rate);
            }
        }

        return new Terms(
            name,
            new Money(monthlyBasePrice, currency),
            annualPrice is decimal price ? new Money(price, currency) : null,
            interval,
            rates);
    }

    private void Adopt(Terms terms)
    {
        Name = terms.Name;
        MonthlyBasePrice = terms.Monthly;
        AnnualPrice = terms.Annual;
        Interval = terms.Interval;
        _overageRates = terms.Rates;
    }
}
