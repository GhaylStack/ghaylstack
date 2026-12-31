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

    private BillingPlan(string canonicalKey, Terms terms)
    {
        Id = Guid.CreateVersion7();
        Key = canonicalKey;
        IsActive = true;
        CreatedAtUtc = DateTime.UtcNow;
        Adopt(terms);
    }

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

    public int TermMonths => CurrentTerm.Months;

    public Money TermPrice
    {
        get
        {
            var (months, quotedPrice) = CurrentTerm;
            return quotedPrice ?? MonthlyBasePrice * months;
        }
    }

    private (int Months, Money? QuotedPrice) CurrentTerm => Interval switch
    {
        PlanInterval.Yearly => (12, AnnualPrice),
        _ => (1, MonthlyBasePrice)
    };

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
        var monthly = new Money(monthlyBasePrice, currency);
        var terms = PrepareTerms(name, monthly, annualPrice, interval, overageRates);
        return new BillingPlan(CanonicalKey(key), terms);
    }

    public void Update(
        string name,
        decimal monthlyBasePrice,
        IReadOnlyDictionary<QuotaResource, decimal>? overageRates,
        PlanInterval interval = PlanInterval.Monthly,
        decimal? annualPrice = null)
    {
        var monthly = MonthlyBasePrice with { Amount = monthlyBasePrice };
        Adopt(PrepareTerms(name, monthly, annualPrice, interval, overageRates));
        RecordRevision();
    }

    public void Deactivate()
    {
        IsActive = false;
        RecordRevision();
    }

    public decimal GetOverageRate(QuotaResource resource) =>
        _overageRates.GetValueOrDefault(resource, 0m);

    private void RecordRevision() => UpdatedAtUtc = DateTime.UtcNow;

    private readonly record struct Terms(
        string Name,
        Money Monthly,
        Money? Annual,
        PlanInterval Interval,
        Dictionary<QuotaResource, decimal> Rates);

    private static Terms PrepareTerms(
        string name,
        Money monthlyBasePrice,
        decimal? annualPrice,
        PlanInterval interval,
        IReadOnlyDictionary<QuotaResource, decimal>? overageRates)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        CheckPrice(monthlyBasePrice.Amount, nameof(monthlyBasePrice), "Price cannot be negative.");
        CheckPrice(annualPrice, nameof(annualPrice), "Annual price cannot be negative.");

        var annual = annualPrice is decimal amount ? monthlyBasePrice with { Amount = amount } : null;
        return new Terms(name, monthlyBasePrice, annual, interval, OwnRates(overageRates));
    }

    private static void CheckPrice(decimal? price, string parameter, string message)
    {
        if (price is < 0m)
        {
            throw new ArgumentOutOfRangeException(parameter, message);
        }
    }

    private static Dictionary<QuotaResource, decimal> OwnRates(
        IReadOnlyDictionary<QuotaResource, decimal>? source)
    {
        var rates = new Dictionary<QuotaResource, decimal>();
        if (source is not null)
        {
            foreach (var (resource, rate) in source)
            {
                rates.Add(resource, rate);
            }
        }

        return rates;
    }

    private void Adopt(Terms terms) =>
        (Name, MonthlyBasePrice, AnnualPrice, Interval, _overageRates) = terms;
}
