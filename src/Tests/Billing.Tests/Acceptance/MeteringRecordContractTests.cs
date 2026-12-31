using System;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Domain;
using Xunit;

namespace GhaylStack.Billing.Tests.Acceptance;

public sealed class MeteringRecordContractTests
{
    private const string Tenant = "  Pilot-e\u0301-42 ";
    private const WalletTransactionKind Adjustment = WalletTransactionKind.Adjustment;
    private static readonly Guid WalletKey = new("e34ec6b3-f58a-4441-bc12-e67b300715ce");

    [Fact]
    public void InternalPostingKeepsTheExactAmountAndSuppliedMetadata()
    {
        var input = new Money(-0.1234500m, "omr");
        var start = DateTime.UtcNow;
        var entry = WalletTransaction.Create(
            walletId: WalletKey, tenantId: Tenant, amount: input,
            kind: (WalletTransactionKind)91, description: "  correction\t", referenceId: null);
        var finish = DateTime.UtcNow;

        AssertFresh(entry, entry.CreatedAtUtc, start, finish);
        Assert.Equal(WalletKey, entry.WalletId);
        Assert.Equal(Tenant, entry.TenantId);
        Assert.Same(input, entry.Amount);
        Assert.Equal(decimal.GetBits(-0.1234500m), decimal.GetBits(entry.Amount.Amount));
        Assert.Equal("OMR", entry.Amount.Currency);
        Assert.Equal(91, (int)entry.Kind);
        Assert.Equal("  correction\t", entry.Description);
        Assert.Null(entry.ReferenceId);
    }

    [Fact]
    public void TwoCreationsWithTheSameTopupReferenceBothProduceFreshEntities()
    {
        var amount = Money.Zero();
        WalletTransaction Create() => WalletTransaction.Create(
            WalletKey, Tenant, amount, WalletTransactionKind.Topup, "same request", "ref-12");

        var start = DateTime.UtcNow;
        var first = Create();
        var between = DateTime.UtcNow;
        var second = Create();
        var finish = DateTime.UtcNow;

        AssertFresh(first, first.CreatedAtUtc, start, between);
        AssertFresh(second, second.CreatedAtUtc, between, finish);
        Assert.NotSame(first, second);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal("ref-12", first.ReferenceId);
        Assert.Equal("ref-12", second.ReferenceId);
        Assert.Equal(0, (int)first.Kind);
        Assert.Same(amount, first.Amount);
        Assert.Same(amount, second.Amount);
    }

    [Fact]
    public void TheInternalFactoryDoesNotApplyWalletOrColumnValidation()
    {
        string longTenant = new('t', 65);
        string longDescription = new('d', 257);
        string longReference = new('r', 129);
        var amount = new Money(decimal.MinValue, "many-letters");
        var large = WalletTransaction.Create(Guid.Empty, longTenant, amount, Adjustment, longDescription, longReference);
        var blank = WalletTransaction.Create(Guid.Empty, " ", amount, Adjustment, "\t", "");
        var absent = WalletTransaction.Create(Guid.Empty, null!, null!, Adjustment, null!, null);

        Assert.Equal(Guid.Empty, large.WalletId);
        Assert.Equal(longTenant, large.TenantId);
        Assert.Same(amount, large.Amount);
        Assert.Equal(longDescription, large.Description);
        Assert.Equal(longReference, large.ReferenceId);
        Assert.Equal(" ", blank.TenantId);
        Assert.Equal("\t", blank.Description);
        Assert.Equal("", blank.ReferenceId);
        Assert.Null(absent.TenantId);
        Assert.Null(absent.Amount);
        Assert.Null(absent.Description);
        Assert.Null(absent.ReferenceId);
    }

    [Fact]
    public void WalletOwnsSignedEntriesSeparatelyFromInputsAndRunningBalance()
    {
        var wallet = Wallet.Create("Pilot", "OMR");
        var deposit = new Money(6.25003m, "omr");
        var withdrawal = new Money(1.12501m, "omr");
        var start = DateTime.UtcNow;
        var incoming = wallet.Credit(deposit, Adjustment, "funds", "cr-1");
        var middle = DateTime.UtcNow;

        Assert.Same(incoming, Assert.Single(wallet.Transactions));
        Assert.NotSame(deposit, incoming.Amount);
        Assert.NotSame(wallet.Balance, incoming.Amount);
        Assert.Equal(deposit, incoming.Amount);
        Assert.Equal(deposit, wallet.Balance);
        Assert.InRange(Assert.NotNull(wallet.UpdatedAtUtc), start, middle);

        var outgoing = wallet.Debit(withdrawal, Adjustment, "refund", "dr-2");
        var finish = DateTime.UtcNow;
        AssertFresh(incoming, incoming.CreatedAtUtc, start, middle);
        AssertFresh(outgoing, outgoing.CreatedAtUtc, middle, finish);
        Assert.Equal(wallet.Id, incoming.WalletId);
        Assert.Equal(wallet.Id, outgoing.WalletId);
        Assert.Equal(wallet.TenantId, incoming.TenantId);
        Assert.Equal(wallet.TenantId, outgoing.TenantId);
        Assert.Equal(Adjustment, incoming.Kind);
        Assert.Equal(Adjustment, outgoing.Kind);
        Assert.Equal("cr-1", incoming.ReferenceId);
        Assert.Equal("dr-2", outgoing.ReferenceId);
        Assert.NotSame(withdrawal, outgoing.Amount);
        Assert.NotSame(incoming.Amount, outgoing.Amount);
        Assert.NotSame(wallet.Balance, outgoing.Amount);
        Assert.NotSame(wallet.Balance, incoming.Amount);
        Assert.Equal(new Money(-1.12501m, "OMR"), outgoing.Amount);
        Assert.Equal(1.12501m, withdrawal.Amount);
        Assert.Equal(6.25003m, incoming.Amount.Amount);
        Assert.Equal(new Money(5.12502m, "OMR"), wallet.Balance);
        Assert.Contains(wallet.Transactions, item => ReferenceEquals(incoming, item));
        Assert.Contains(wallet.Transactions, item => ReferenceEquals(outgoing, item));
        var updated = Assert.NotNull(wallet.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, updated.Kind);
        Assert.InRange(updated, middle, finish);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WalletMeasuresBothTextLimitsInUtf16CodeUnits(bool debit)
    {
        var wallet = Wallet.Create("Pilot", "OMR");
        wallet.Credit(new Money(5m, "OMR"), Adjustment, "seed", null);
        string description = new string('d', 254) + "\U0001F4E6";
        string reference = new string('r', 126) + "\U0001F4E6";
        var amount = new Money(0.01m, "OMR");
        var accepted = Post(wallet, debit, amount, description, reference);
        Assert.Equal(description, accepted.Description);
        Assert.Equal(reference, accepted.ReferenceId);

        WalletTransaction[] before = [.. wallet.Transactions];
        var balance = wallet.Balance;
        var modified = wallet.UpdatedAtUtc;
        Assert.Throws<ArgumentException>("description", () => Post(wallet, debit, amount, description + "x", reference));
        Assert.Throws<ArgumentException>("referenceId", () => Post(wallet, debit, amount, description, reference + "x"));
        Assert.Equal(balance, wallet.Balance);
        Assert.Equal(modified, wallet.UpdatedAtUtc);
        Assert.Equal(before, wallet.Transactions);
        Assert.Contains(wallet.Transactions, item => ReferenceEquals(accepted, item));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WalletRejectionsPreserveExistingState(bool debit)
    {
        var wallet = Wallet.Create("Pilot", "OMR");
        var initial = wallet.Credit(new Money(8m, "OMR"), Adjustment, "seed", null);
        var modified = wallet.UpdatedAtUtc;
        var unit = new Money(1m, "OMR");

        void Unchanged()
        {
            Assert.Equal(new Money(8m, "OMR"), wallet.Balance);
            Assert.Same(initial, Assert.Single(wallet.Transactions));
            Assert.Equal(modified, wallet.UpdatedAtUtc);
        }

        Assert.Throws<ArgumentNullException>("amount", () => Post(wallet, debit, null!, "valid", null));
        Unchanged();
        Assert.Throws<ArgumentOutOfRangeException>("amount.Amount", () => Post(wallet, debit, Money.Zero(), "valid", null));
        Unchanged();
        Assert.Throws<ArgumentOutOfRangeException>("amount.Amount", () => Post(wallet, debit, unit * -1m, "valid", null));
        Unchanged();
        Assert.Throws<ArgumentNullException>("description", () => Post(wallet, debit, unit, null!, null));
        Unchanged();
        Assert.Throws<ArgumentException>("description", () => Post(wallet, debit, unit, "", null));
        Unchanged();
        Assert.Throws<ArgumentException>("description", () => Post(wallet, debit, unit, "\t\u00A0", null));
        Unchanged();
        Assert.Throws<InvalidOperationException>(() => Post(wallet, debit, new Money(1m, "USD"), "valid", null));
        Unchanged();
        if (debit)
        {
            Assert.Throws<InvalidOperationException>(() => wallet.Debit(new Money(8.00001m, "OMR"), Adjustment, "excess", null));
        }
        else
        {
            Assert.Throws<OverflowException>(() => wallet.Credit(new Money(decimal.MaxValue, "OMR"), Adjustment, "excess", null));
        }
        Unchanged();
    }

    private static WalletTransaction Post(Wallet wallet, bool debit, Money amount, string description, string? reference) =>
        debit ? wallet.Debit(amount, Adjustment, description, reference)
              : wallet.Credit(amount, Adjustment, description, reference);

    [Theory]
    [InlineData(2000, 1, QuotaResource.ApiCalls, 0)]
    [InlineData(2100, 12, QuotaResource.StorageBytes, 1)]
    [InlineData(2000, 12, QuotaResource.Users, 2)]
    [InlineData(2100, 1, QuotaResource.ActiveFeatureFlags, 3)]
    [InlineData(2036, 4, (QuotaResource)91, 91)]
    public void RepeatedCaptureUsesCreationTimeAndRetainsThePeriodAndResource(
        int year, int month, QuotaResource category, int code)
    {
        string tenant = Tenant + new string('q', 65);
        UsageSnapshot Capture() => UsageSnapshot.Capture(
            tenantId: tenant, periodYear: year, periodMonth: month,
            resource: category, usedUnits: 120L, limitUnits: 95L);

        var start = DateTime.UtcNow;
        var first = Capture();
        var middle = DateTime.UtcNow;
        var next = Capture();
        var finish = DateTime.UtcNow;

        AssertFresh(first, first.CapturedAtUtc, start, middle);
        AssertFresh(next, next.CapturedAtUtc, middle, finish);
        Assert.NotSame(first, next);
        Assert.NotEqual(first.Id, next.Id);
        Assert.Equal(tenant, first.TenantId);
        Assert.Equal(year, first.PeriodYear);
        Assert.Equal(month, first.PeriodMonth);
        Assert.Equal(code, (int)first.Resource);
        Assert.Equal(25L, first.Overage);
    }

    [Fact]
    public void TenantValidationPrecedesBothCalendarChecks()
    {
        Assert.Throws<ArgumentNullException>("tenantId", () =>
            UsageSnapshot.Capture(null!, 1999, 13, QuotaResource.Users, 0L, 0L));
        Assert.Throws<ArgumentException>("tenantId", () =>
            UsageSnapshot.Capture("", 1999, 13, QuotaResource.Users, 0L, 0L));
        Assert.Throws<ArgumentException>("tenantId", () =>
            UsageSnapshot.Capture(" \u00A0\t", 2101, 0, QuotaResource.Users, 0L, 0L));
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(1999)]
    [InlineData(2101)]
    [InlineData(int.MaxValue)]
    public void AnInvalidYearIsReportedBeforeAnInvalidMonth(int year)
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>("periodYear", () =>
            UsageSnapshot.Capture(Tenant, year, 13, QuotaResource.StorageBytes, 0L, 0L));
        Assert.Equal(year, Assert.IsType<int>(error.ActualValue));
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(0)]
    [InlineData(13)]
    [InlineData(int.MaxValue)]
    public void AnInvalidMonthReportsTheOffendingValue(int month)
    {
        var error = Assert.Throws<ArgumentOutOfRangeException>("periodMonth", () =>
            UsageSnapshot.Capture(Tenant, 2000, month, QuotaResource.Users, 0L, 0L));
        Assert.Equal(month, Assert.IsType<int>(error.ActualValue));
    }

    [Theory]
    [InlineData(12L, 5L, 7L)]
    [InlineData(5L, 5L, 0L)]
    [InlineData(3L, 5L, 0L)]
    [InlineData(-2L, -5L, 3L)]
    [InlineData(-5L, -2L, 0L)]
    [InlineData(long.MinValue, long.MaxValue, 0L)]
    [InlineData(long.MinValue, long.MinValue, 0L)]
    [InlineData(-1L, long.MinValue, long.MaxValue)]
    [InlineData(long.MaxValue, 0L, long.MaxValue)]
    [InlineData(long.MaxValue, long.MaxValue - 1L, 1L)]
    public void ExcessUsesSignedCountersAndNeverUnderflowsBelowTheLimit(long used, long limit, long expected)
    {
        var snapshot = UsageSnapshot.Capture(Tenant, 2024, 2, QuotaResource.ApiCalls, used, limit);
        Assert.Equal(expected, snapshot.Overage);
        Assert.Equal(used, snapshot.UsedUnits);
        Assert.Equal(limit, snapshot.LimitUnits);
    }

    [Theory]
    [InlineData(long.MaxValue, -1L)]
    [InlineData(0L, long.MinValue)]
    [InlineData(long.MaxValue, long.MinValue)]
    public void ExcessOverflowIsDeferredUntilThePropertyIsRead(long used, long limit)
    {
        var snapshot = UsageSnapshot.Capture(Tenant, 2024, 2, QuotaResource.ApiCalls, used, limit);
        Assert.Throws<OverflowException>(() => snapshot.Overage);
        Assert.Equal(used, snapshot.UsedUnits);
        Assert.Equal(limit, snapshot.LimitUnits);
        Assert.Throws<OverflowException>(() => snapshot.Overage);
    }

    private static void AssertFresh(BaseEntity<Guid> entity, DateTime created, DateTime start, DateTime finish)
    {
        Assert.NotEqual(Guid.Empty, entity.Id);
        Assert.Equal(7, entity.Id.Version);
        Assert.Equal(DateTimeKind.Utc, created.Kind);
        Assert.InRange(created, start, finish);
        Assert.Empty(entity.DomainEvents);
        entity.ClearDomainEvents();
        Assert.Empty(entity.DomainEvents);
    }
}
