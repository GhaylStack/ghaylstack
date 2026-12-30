using System;
using System.Globalization;
using System.Text.Json;
using GhaylStack.Framework.Core.Domain;
using Xunit;

namespace GhaylStack.Framework.Tests.Acceptance;

public sealed class MoneyValueContractTests
{
    [Fact]
    public void CreationUsesInvariantCasingWithoutTrimmingOrQuantizing()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            const decimal original = -7.1200300m;
            var value = new Money(amount: original, currency: "\tinr-e\u0301/extra ");

            Assert.Equal("\tINR-E\u0301/EXTRA ", value.Currency);
            Assert.Equal(decimal.GetBits(original), decimal.GetBits(value.Amount));
            Assert.Equal(3, Money.FractionDigits(currency: "oMr"));
            Assert.Equal("INR", Money.Zero(currency: "inr").Currency);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void DecimalExtremesAndScaleSurviveConstruction()
    {
        decimal[] values = [decimal.MinValue, -0.0000000m, 0.0000000000000000000000000001m, decimal.MaxValue];
        foreach (decimal input in values)
        {
            var stored = new Money(input, "r");
            Assert.Equal(decimal.GetBits(input), decimal.GetBits(stored.Amount));
        }
    }

    [Theory]
    [InlineData(Money.DefaultCurrency, 3)]
    [InlineData("omr", 3)]
    [InlineData("OmR", 3)]
    [InlineData(" oMr ", 2)]
    [InlineData("OMR\0", 2)]
    [InlineData("JPY", 2)]
    [InlineData("", 2)]
    [InlineData("\u2003", 2)]
    [InlineData(null, 2)]
    public void PrecisionLookupDoesNotValidateOrTrim(string? label, int places) =>
        Assert.Equal(places, Money.FractionDigits(label!));

    [Fact]
    public void ZeroDefaultsOnlyWhenTheCallerOmitsTheCurrency()
    {
        var first = Money.Zero();
        var second = Money.Zero("oMr");
        Assert.Equal(0m, first.Amount);
        Assert.Equal("OMR", first.Currency);
        Assert.Equal(first, second);
        Assert.NotSame(first, second);
        Assert.Equal(" OMR ", Money.Zero(" oMr ").Currency);
        Assert.Throws<ArgumentNullException>("currency", () => Money.Zero(null!));
        Assert.Throws<ArgumentNullException>("currency", () => new Money(0m, null!));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("\t\u00A0\r\n\u3000")]
    public void BothConstructionPathsRejectBlankLabels(string label)
    {
        Assert.Throws<ArgumentException>("currency", () => new Money(-1m, label));
        Assert.Throws<ArgumentException>("currency", () => Money.Zero(label));
    }

    [Fact]
    public void RecordIdentityCombinesNumericEqualityWithTheExactStoredLabel()
    {
        var value = new Money(2.0m, "usd");
        var peer = new Money(2.00m, "USD");
        var changedLabel = value with { Currency = "usd" };
        var changedAmount = value with { Amount = 2.01m };

        Assert.Equal(value, peer);
        Assert.True(value.Equals((object)peer));
        Assert.True(value == peer);
        Assert.Equal(value.GetHashCode(), peer.GetHashCode());
        Assert.True(value != changedAmount);
        Assert.NotEqual(value, changedLabel);
        Assert.Equal("usd", changedLabel.Currency);
        Assert.Equal("USD", value.Currency);
        Assert.Equal(2.0m, value.Amount);
        Assert.Throws<InvalidOperationException>(() => value.Add(changedLabel));
        Assert.Contains("USD", value.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ACanonicalValueRoundTripsThroughTheDefaultJsonSerializer()
    {
        var input = new Money(-635.00002100m, " e\u0301/promo ");
        var copy = JsonSerializer.Deserialize<Money>(JsonSerializer.Serialize(input));

        Assert.NotNull(copy);
        Assert.NotSame(input, copy);
        Assert.Equal(input.Currency, copy.Currency);
        Assert.Equal(decimal.GetBits(input.Amount), decimal.GetBits(copy.Amount));
    }

    [Fact]
    public void CombiningAndScalingKeepSubunitDigitsUntilExplicitRounding()
    {
        var unit = new Money(1.20003m, "OMR");
        var offset = new Money(-0.00004m, "omr");
        Assert.Equal(new Money(1.19999m, "OMR"), unit.Add(other: offset));
        Assert.Equal(new Money(1.20007m, "OMR"), unit.Subtract(other: offset));
        Assert.Equal(new Money(-1.800045m, "OMR"), unit.Multiply(factor: -1.5m));
        Assert.Equal(unit.Add(offset), unit + offset);
        Assert.Equal(unit.Subtract(offset), unit - offset);
        Assert.Equal(unit.Multiply(-1.5m), unit * -1.5m);
        Assert.Equal(Money.Zero(), unit * 0m);
        Assert.Equal(new Money(1.800m, "OMR"), (unit * 1.5m).Round(decimals: 3));
        Assert.Equal(1.20003m, unit.Amount);
        Assert.Equal(-0.00004m, offset.Amount);
    }

    [Theory]
    [InlineData("2.345", 2, "2.35")]
    [InlineData("-2.345", 2, "-2.35")]
    [InlineData("-2.344", 2, "-2.34")]
    [InlineData("0.5", 0, "1")]
    [InlineData("-0.5", 0, "-1")]
    [InlineData("0.0000000000000000000000000005", 27, "0.000000000000000000000000001")]
    [InlineData("0.0000000000000000000000000005", 28, "0.0000000000000000000000000005")]
    public void OnlyExactMidpointsBreakAwayFromZero(string input, int digits, string expected)
    {
        var value = new Money(decimal.Parse(input, CultureInfo.InvariantCulture), "JPY");
        var rounded = value.Round(digits);
        Assert.Equal(decimal.Parse(expected, CultureInfo.InvariantCulture), rounded.Amount);
        Assert.Equal("JPY", rounded.Currency);
        Assert.NotSame(value, rounded);
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(-1)]
    [InlineData(29)]
    [InlineData(int.MaxValue)]
    public void InvalidPrecisionNamesTheParameter(int digits) =>
        Assert.Throws<ArgumentOutOfRangeException>("decimals", () => Money.Zero().Round(digits));

    [Theory]
    [InlineData("uSd")]
    [InlineData(" \t")]
    [InlineData(null)]
    public void NeutralOperationsProduceSeparateRecordsAndRespectRawInitializers(string? label)
    {
        var source = Money.Zero("eur");
        var left = source with { Amount = 11.50m, Currency = label! };
        var right = new Money(0m, "eur") { Currency = label! };

        Money[] outputs =
        [
            left + right, left - right, left * 1m, left.Round(28),
            left.Add(right), left.Subtract(right), left.Multiply(1m)
        ];
        foreach (var result in outputs)
        {
            Assert.NotSame(left, result);
            Assert.NotSame(right, result);
            Assert.Equal(11.50m, result.Amount);
            Assert.Equal(label, result.Currency);
        }
        Assert.Equal(Money.Zero("EUR"), source);
        Assert.Equal(label, left.Currency);
        Assert.Equal(label, right.Currency);
    }

    [Fact]
    public void CanonicallyEquivalentUnicodeLabelsRemainDistinct()
    {
        var composed = new Money(1m, "\u00E9");
        var split = new Money(1m, "e\u0301");
        Assert.NotEqual(composed, split);
        Assert.Throws<InvalidOperationException>(() => composed + split);
        Assert.Throws<InvalidOperationException>(() => composed - split);
    }

    [Fact]
    public void LabelMismatchPrecedesArithmeticAndNamesOperandsInOrder()
    {
        var high = new Money(decimal.MaxValue, "eur");
        var low = new Money(decimal.MinValue, "eur");
        var one = new Money(1m, "omr");
        const string expected = "Cannot combine amounts in EUR and OMR.";
        Assert.Equal(expected, Assert.Throws<InvalidOperationException>(() => high.Add(one)).Message);
        Assert.Equal(expected, Assert.Throws<InvalidOperationException>(() => high + one).Message);
        Assert.Equal(expected, Assert.Throws<InvalidOperationException>(() => low.Subtract(one)).Message);
        Assert.Equal(expected, Assert.Throws<InvalidOperationException>(() => low - one).Message);
        Assert.Equal(decimal.MaxValue, high.Amount);
        Assert.Equal(decimal.MinValue, low.Amount);
        Assert.Equal(1m, one.Amount);
    }

    [Fact]
    public void DecimalRangeFailuresDoNotAlterTheOperands()
    {
        var high = new Money(decimal.MaxValue, "eur");
        var low = new Money(decimal.MinValue, "eur");
        var one = new Money(1m, "eur");
        Assert.Throws<OverflowException>(() => high + one);
        Assert.Throws<OverflowException>(() => high.Add(one));
        Assert.Throws<OverflowException>(() => low - one);
        Assert.Throws<OverflowException>(() => low.Subtract(one));
        Assert.Throws<OverflowException>(() => high * 2m);
        Assert.Throws<OverflowException>(() => high.Multiply(2m));
        Assert.Equal(decimal.MaxValue, high.Amount);
        Assert.Equal(decimal.MinValue, low.Amount);
        Assert.Equal(1m, one.Amount);
    }

    [Fact]
    public void MissingOperandsIdentifyThePublicParameterAndPreferTheLeftSide()
    {
        var value = Money.Zero();
        Money missing = null!;
        Assert.Throws<ArgumentNullException>("other", () => value.Add(missing));
        Assert.Throws<ArgumentNullException>("other", () => value.Subtract(missing));
        Assert.Throws<ArgumentNullException>("left", () => missing + value);
        Assert.Throws<ArgumentNullException>("left", () => missing - value);
        Assert.Throws<ArgumentNullException>("right", () => value + missing);
        Assert.Throws<ArgumentNullException>("right", () => value - missing);
        Assert.Throws<ArgumentNullException>("left", () => missing + missing);
        Assert.Throws<ArgumentNullException>("left", () => missing - missing);
        Assert.Throws<ArgumentNullException>("left", () => missing * 0m);
    }
}
