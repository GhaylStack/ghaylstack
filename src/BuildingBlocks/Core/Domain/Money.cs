#nullable enable

using System;
using System.Runtime.CompilerServices;

namespace GhaylStack.Framework.Core.Domain;

public sealed record Money
{
    public const string DefaultCurrency = "OMR";

    public decimal Amount { get; init; }
    public string Currency { get; init; }

    public Money(decimal amount, string currency)
    {
        Amount = amount;
        Currency = NormalizeCurrency(currency);
    }

    public static Money Zero(string currency = DefaultCurrency) => new(0m, currency);

    public static int FractionDigits(string currency) =>
        string.Equals(currency, DefaultCurrency, StringComparison.OrdinalIgnoreCase) ? 3 : 2;

    public Money Add(Money other) => Combine(this, other, decimal.Add);

    public Money Subtract(Money other) => Combine(this, other, decimal.Subtract);

    public Money Multiply(decimal factor) => this * factor;

    public Money Round(int decimals) =>
        this with { Amount = decimal.Round(Amount, decimals, MidpointRounding.AwayFromZero) };

    public static Money operator +(Money left, Money right) => Combine(left, right, decimal.Add);

    public static Money operator -(Money left, Money right) => Combine(left, right, decimal.Subtract);

    public static Money operator *(Money left, decimal right)
    {
        ArgumentNullException.ThrowIfNull(left);
        return left with { Amount = left.Amount * right };
    }

    private static string NormalizeCurrency(string currency)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currency);
        return currency.ToUpperInvariant();
    }

    // Both entry points use this rule. Capture "other" or "right" at the call site.
    private static Money Combine(
        Money left,
        Money right,
        Func<decimal, decimal, decimal> operation,
        [CallerArgumentExpression(nameof(right))] string? rightName = null)
    {
        ArgumentNullException.ThrowIfNull(left);
        ArgumentNullException.ThrowIfNull(right, rightName);
        if (!string.Equals(left.Currency, right.Currency, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Cannot combine amounts in {left.Currency} and {right.Currency}.");
        }

        return left with { Amount = operation(left.Amount, right.Amount) };
    }
}
