#nullable enable

using System;

namespace GhaylStack.Framework.Core.Domain;

public sealed record Money
{
    public const string DefaultCurrency = "OMR";

    public decimal Amount { get; init; }
    public string Currency { get; init; }

    public Money(decimal amount, string currency)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        Amount = amount;
        Currency = currency.ToUpperInvariant();
    }

    public static Money Zero(string currency = DefaultCurrency) => new(0m, currency);

    public static int FractionDigits(string currency) =>
        string.Equals(currency, DefaultCurrency, StringComparison.OrdinalIgnoreCase) ? 3 : 2;

    public Money Add(Money other) => WithAmount(Amount + MatchingAmount(other));

    public Money Subtract(Money other) => WithAmount(Amount - MatchingAmount(other));

    public Money Multiply(decimal factor) => WithAmount(Amount * factor);

    public Money Round(int decimals) =>
        WithAmount(decimal.Round(Amount, decimals, MidpointRounding.AwayFromZero));

    public static Money operator +(Money left, Money right)
    {
        RequireOperands(left, right);
        return left.Add(right);
    }

    public static Money operator -(Money left, Money right)
    {
        RequireOperands(left, right);
        return left.Subtract(right);
    }

    public static Money operator *(Money left, decimal right)
    {
        ArgumentNullException.ThrowIfNull(left);
        return left.Multiply(right);
    }

    private static void RequireOperands(Money left, Money right)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right);
    }

    private decimal MatchingAmount(Money other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (!string.Equals(Currency, other.Currency, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Cannot combine amounts in {Currency} and {other.Currency}.");
        }

        return other.Amount;
    }

    // A copy keeps even a label explicitly supplied by an init accessor.
    private Money WithAmount(decimal amount) => this with { Amount = amount };
}
