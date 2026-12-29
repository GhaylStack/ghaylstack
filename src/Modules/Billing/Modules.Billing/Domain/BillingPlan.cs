using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Billing.Contracts;

namespace GhaylStack.Modules.Billing.Domain;

public sealed class BillingPlan : BaseEntity<Guid>, IGlobalEntity
{
    private Dictionary<QuotaResource, decimal> _overageRates = [];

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
    public IReadOnlyDictionary<QuotaResource, decimal> OverageRates => _overageRates.AsReadOnly();
    public int TermMonths => Interval == PlanInterval.Yearly ? 12 : 1;
    public Money TermPrice => Interval == PlanInterval.Yearly
        ? AnnualPrice ?? MonthlyBasePrice.Multiply(12m)
        : MonthlyBasePrice;

    // Database, subscription and tenant configuration keys share this lowercase wire format.
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Globalization", "CA1308",
        Justification = "Plan keys must remain compatible with the existing lowercase identifiers in persistent storage.")]
    internal static string CanonicalKey(string key) => key.ToLowerInvariant();

    public static BillingPlan Create(
        string key, string name, string currency, decimal monthlyBasePrice,
        IReadOnlyDictionary<QuotaResource, decimal>? overageRates = null,
        PlanInterval interval = PlanInterval.Monthly, decimal? annualPrice = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        var plan = new BillingPlan
        {
            Id = Guid.CreateVersion7(),
            Key = CanonicalKey(key),
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        plan.SetTerms(name, currency, monthlyBasePrice, overageRates, interval, annualPrice);
        return plan;
    }

    public void Update(
        string name, decimal monthlyBasePrice, IReadOnlyDictionary<QuotaResource, decimal>? overageRates,
        PlanInterval interval = PlanInterval.Monthly, decimal? annualPrice = null)
    {
        SetTerms(name, Currency, monthlyBasePrice, overageRates, interval, annualPrice);
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public void Deactivate()
    {
        IsActive = false;
        UpdatedAtUtc = DateTime.UtcNow;
    }

    public decimal GetOverageRate(QuotaResource resource) => _overageRates.GetValueOrDefault(resource);

    private void SetTerms(
        string name, string currency, decimal monthlyBasePrice,
        IReadOnlyDictionary<QuotaResource, decimal>? overageRates, PlanInterval interval, decimal? annualPrice)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (monthlyBasePrice < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(monthlyBasePrice), "Price cannot be negative.");
        }

        if (annualPrice < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(annualPrice), "Annual price cannot be negative.");
        }

        // Construct the full replacement before changing a tracked plan.
        var monthly = new Money(monthlyBasePrice, currency);
        var annual = annualPrice is { } amount ? new Money(amount, monthly.Currency) : null;
        var rates = overageRates is null ? [] : new Dictionary<QuotaResource, decimal>(overageRates);

        Name = name;
        Interval = interval;
        MonthlyBasePrice = monthly;
        AnnualPrice = annual;
        _overageRates = rates;
    }
}
