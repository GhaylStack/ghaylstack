using System.Globalization;
using GhaylStack.Framework.Core.Domain;
using Xunit;

namespace GhaylStack.Framework.Tests.Core.Compatibility;

public sealed class CurrencyArithmeticContractTests
{
    [Fact]
    public void ConstructorAndCopiesPreserveScaleAndCurrencyIdentity()
    {
        const decimal amount = -123.4567890123456789012345m;
        var value = new Money(amount: amount, currency: "oMr");
        var equal = new Money(amount, "OMR");
        var copy = value with { Currency = "USD", Amount = 0m };

        Assert.Equal(equal, value);
        Assert.Equal(equal.GetHashCode(), value.GetHashCode());
        Assert.Equal(amount, value.Amount);
        Assert.Equal("OMR", value.Currency);
        Assert.Equal(Money.Zero(currency: "usd"), copy);
        Assert.NotEqual(value, copy);
        Assert.Equal(" OMR ", new Money(0m, " oMr ").Currency);
        Assert.Equal("OMR", Money.DefaultCurrency);
        Assert.Equal(new Money(0m, "OMR"), Money.Zero());
    }

    [Fact]
    public void CurrencyNormalizationIgnoresTheCallersCasingRules()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            Assert.Equal("INR", Money.Zero("inr").Currency);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void CanonicallyEquivalentLabelsStillRequireAnOrdinalMatch()
    {
        var composed = Money.Zero("\u00c9");
        var decomposed = Money.Zero("E\u0301");
        Assert.Throws<InvalidOperationException>(() => composed + decomposed);
        Assert.Throws<InvalidOperationException>(() => composed - decomposed);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\u00A0\t\u2003")]
    public void BlankCurrencyCannotBeConstructedOrUsedForZero(string currency)
    {
        Assert.Throws<ArgumentException>(nameof(currency), () => new Money(0m, currency));
        Assert.Throws<ArgumentException>(nameof(currency), () => Money.Zero(currency));
    }

    [Fact]
    public void NullCurrencyIsAnArgumentError()
    {
        Assert.Throws<ArgumentNullException>("currency", () => new Money(1m, null!));
        Assert.Throws<ArgumentNullException>("currency", () => Money.Zero(null!));
    }

    [Theory]
    [InlineData("OMR", 3)]
    [InlineData("oMr", 3)]
    [InlineData("USD", 2)]
    [InlineData("JPY", 2)]
    [InlineData(" OMR", 2)]
    [InlineData("", 2)]
    public void OnlyOmaniRialUsesThreeFractionDigits(string currency, int expected) =>
        Assert.Equal(expected, Money.FractionDigits(currency: currency));

    [Fact]
    public void MethodsAndOperatorsKeepUnroundedResultsAndReturnIndependentRecords()
    {
        var value = new Money(2.00005m, "omr");
        var delta = new Money(-0.00002m, "OMR");
        var sum = value.Add(other: delta);
        var difference = value.Subtract(other: delta);
        var product = value.Multiply(factor: -2.5m);

        Assert.Equal(new Money(2.00003m, "OMR"), sum);
        Assert.Equal(new Money(2.00007m, "OMR"), difference);
        Assert.Equal(new Money(-5.000125m, "OMR"), product);
        Assert.Equal(sum, value + delta);
        Assert.Equal(difference, value - delta);
        Assert.Equal(product, value * -2.5m);
        Assert.Equal(new Money(2.00005m, "OMR"), value);
        Assert.Equal(new Money(-0.00002m, "OMR"), delta);
        Assert.NotSame(value, value + Money.Zero());
        Assert.NotSame(value, value - Money.Zero());
        Assert.NotSame(value, value * 1m);
        Assert.NotSame(value, value.Round(decimals: 5));
    }

    [Theory]
    [InlineData(125, 1, 130)]
    [InlineData(-125, 1, -130)]
    [InlineData(150, 0, 200)]
    [InlineData(-150, 0, -200)]
    [InlineData(124, 1, 120)]
    [InlineData(-124, 1, -120)]
    [InlineData(125, 2, 125)]
    public void DecimalRoundingHandlesTiesOnBothSidesOfZero(int hundredths, int decimals, int expected)
    {
        var original = new Money(hundredths / 100m, "usd");
        Assert.Equal(new Money(expected / 100m, "USD"), original.Round(decimals));
        Assert.Equal(hundredths / 100m, original.Amount);
    }

    [Fact]
    public void InvalidPrecisionAndDecimalOverflowAreObservable()
    {
        var value = new Money(decimal.MaxValue, "USD");
        Assert.Throws<ArgumentOutOfRangeException>(() => value.Round(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => value.Round(29));
        Assert.Throws<OverflowException>(() => value + new Money(1m, "USD"));
        Assert.Throws<OverflowException>(() => value * 2m);
    }

    [Fact]
    public void DistinctCurrencyErrorsIdentifyBothSidesOfEachOperation()
    {
        var left = Money.Zero("omr");
        var right = Money.Zero("usd");
        AssertMismatch(() => left.Add(right));
        AssertMismatch(() => left.Subtract(right));
        AssertMismatch(() => left + right);
        AssertMismatch(() => left - right);

        static void AssertMismatch(Func<Money> operation)
        {
            var error = Assert.Throws<InvalidOperationException>(operation);
            Assert.Contains("OMR", error.Message, StringComparison.Ordinal);
            Assert.Contains("USD", error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ArithmeticRequiresEveryMoneyOperand()
    {
        var value = Money.Zero();
        Money missing = null!;
        Assert.Throws<ArgumentNullException>(() => value.Add(missing));
        Assert.Throws<ArgumentNullException>(() => value.Subtract(missing));
        Assert.Throws<ArgumentNullException>(() => value + missing);
        Assert.Throws<ArgumentNullException>(() => missing + value);
        Assert.Throws<ArgumentNullException>(() => value - missing);
        Assert.Throws<ArgumentNullException>(() => missing - value);
        Assert.Throws<ArgumentNullException>(() => missing * 1m);
    }
}
