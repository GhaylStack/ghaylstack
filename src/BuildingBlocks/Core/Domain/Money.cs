namespace GhaylStack.Framework.Core.Domain;

public sealed record Money
{
    public const string DefaultCurrency = "OMR";

    public Money(decimal amount, string currency)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        Amount = amount;
        Currency = currency.ToUpperInvariant();
    }

    public decimal Amount { get; init; }
    public string Currency { get; init; }

    public static Money Zero(string currency = DefaultCurrency) => new(0m, currency);

    public static int FractionDigits(string currency) =>
        string.Equals(currency, DefaultCurrency, StringComparison.OrdinalIgnoreCase) ? 3 : 2;

    public Money Add(Money other)
    {
        RequireMatchingCurrency(other);
        return this with { Amount = Amount + other.Amount };
    }

    public Money Subtract(Money other)
    {
        RequireMatchingCurrency(other);
        return this with { Amount = Amount - other.Amount };
    }

    public Money Multiply(decimal factor) => this with { Amount = Amount * factor };

    public Money Round(int decimals) =>
        this with { Amount = decimal.Round(Amount, decimals, MidpointRounding.AwayFromZero) };

    public static Money operator +(Money left, Money right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return left.Add(right);
    }

    public static Money operator -(Money left, Money right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
        return left.Subtract(right);
    }

    public static Money operator *(Money left, decimal right)
    {
        ArgumentNullException.ThrowIfNull(left);
        return left.Multiply(right);
    }

    private void RequireMatchingCurrency(Money other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (!string.Equals(Currency, other.Currency, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Cannot combine amounts in {Currency} and {other.Currency}.");
        }
    }
}
