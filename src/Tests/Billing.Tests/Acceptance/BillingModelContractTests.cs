using System.Globalization;
using System.Text.Json;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Data.Configurations;
using GhaylStack.Modules.Billing.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Xunit;
using Rates = System.Collections.Generic.Dictionary<GhaylStack.Framework.Shared.Quota.QuotaResource, decimal>;

namespace GhaylStack.Tests.Billing.Acceptance;

public sealed class BillingModelContractTests
{
    [Fact]
    public void ConfigurationsRejectMissingBuilders()
    {
        Assert.Throws<ArgumentNullException>("builder", () => new BillingPlanConfiguration().Configure(null!));
        Assert.Throws<ArgumentNullException>("builder", () => new InvoiceConfiguration().Configure(null!));
        Assert.Throws<ArgumentNullException>("builder", () => new InvoiceLineItemConfiguration().Configure(null!));
        Assert.Throws<ArgumentNullException>("builder", () => new TopupRequestConfiguration().Configure(null!));
        Assert.Throws<ArgumentNullException>("builder", () => new WalletConfiguration().Configure(null!));
        Assert.Throws<ArgumentNullException>("builder", () => new WalletTransactionConfiguration().Configure(null!));
    }

    [Fact]
    public void PlansHaveOneGlobalKeyAndAnOptionalAnnualPrice()
    {
        var plan = Entity<BillingPlan>("Plans");
        Column<string>(plan, "Key", length: 64);
        Column<string>(plan, "Name", length: 128);
        Column<bool>(plan, "IsActive");
        Column<DateTime>(plan, "CreatedAtUtc");
        Column<DateTime?>(plan, "UpdatedAtUtc", optional: true);
        var interval = IntegerEnum<PlanInterval>(plan, "Interval");
        Assert.True(interval.TryGetDefaultValue(out var initial));
        Assert.Equal(PlanInterval.Monthly, initial);
        Assert.Equal(0, (int)PlanInterval.Monthly);
        Assert.Equal(1, (int)PlanInterval.Yearly);
        MoneyColumns(plan, "MonthlyBasePrice", "Currency");
        MoneyColumns(plan, "AnnualPrice", "AnnualPriceCurrency", optional: true);
        Excluded(plan, "Currency", "TermPrice", "TermMonths", "OverageRates");
        Assert.Null(plan.FindProperty("TenantId"));
        Indexes(plan, new IndexShape("IX_Plans_Key", "Key", Unique: true));
    }

    [Fact]
    public void InvoicesEnforceOneNonTopupPerTenantPeriodAndPurpose()
    {
        var invoice = Entity<Invoice>("Invoices");
        Column<string>(invoice, "TenantId", length: 64);
        Column<string>(invoice, "InvoiceNumber", length: 64);
        Column<int>(invoice, "PeriodYear");
        Column<int>(invoice, "PeriodMonth");
        Column<DateTime?>(invoice, "PeriodStartUtc", optional: true);
        Column<DateTime?>(invoice, "PeriodEndUtc", optional: true);
        Column<DateTime>(invoice, "CreatedAtUtc");
        Column<DateTime?>(invoice, "IssuedAtUtc", optional: true);
        Column<DateTime?>(invoice, "DueAtUtc", optional: true);
        Column<DateTime?>(invoice, "PaidAtUtc", optional: true);
        Column<DateTime?>(invoice, "VoidedAtUtc", optional: true);
        Column<string>(invoice, "Notes", length: 2048, optional: true);
        IntegerEnum<InvoiceStatus>(invoice, "Status");
        var purpose = IntegerEnum<InvoicePurpose>(invoice, "Purpose");
        Assert.True(purpose.TryGetDefaultValue(out var initial));
        Assert.Equal(InvoicePurpose.Usage, initial);
        Assert.Equal(0, (int)InvoicePurpose.Usage);
        Assert.Equal(1, (int)InvoicePurpose.Subscription);
        Assert.Equal(2, (int)InvoicePurpose.Topup);
        MoneyColumns(invoice, "SubtotalAmount", "Currency");
        Excluded(invoice, "Currency");
        Children<InvoiceLineItem>(invoice, "LineItems", "_lineItems", "InvoiceId");
        Indexes(invoice,
            new("IX_Invoices_InvoiceNumber", "InvoiceNumber", Unique: true),
            new("IX_Invoices_Status", "Status"),
            new("ux_invoices_tenant_period_purpose", "TenantId,PeriodYear,PeriodMonth,Purpose", true, "\"Purpose\" <> 2"));
    }

    [Fact]
    public void InvoiceLinesKeepTheirOwnCurrencyAndNullableQuotaResource()
    {
        var line = Entity<InvoiceLineItem>("InvoiceLineItems");
        Column<Guid>(line, "InvoiceId");
        Column<string>(line, "Description", length: 512);
        IntegerEnum<InvoiceLineItemKind>(line, "Kind");
        IntegerEnum<QuotaResource?>(line, "Resource", optional: true);
        DecimalColumn(line, "Quantity");
        DecimalColumn(line, "UnitPrice");
        MoneyColumns(line, "Amount", "AmountCurrency");
        Indexes(line, new IndexShape("IX_InvoiceLineItems_InvoiceId", "InvoiceId"));
    }

    [Fact]
    public void TopupRequestsAllowAnUnlinkedInvoiceAndRepeatedTenantStatuses()
    {
        var request = Entity<TopupRequest>("TopupRequests");
        Column<string>(request, "TenantId", length: 64);
        Column<string>(request, "Note", length: 512, optional: true);
        Column<string>(request, "DecisionNote", length: 512, optional: true);
        Column<string>(request, "RequestedBy", length: 64, optional: true);
        Column<Guid?>(request, "InvoiceId", optional: true);
        Column<DateTime>(request, "CreatedAtUtc");
        Column<DateTime?>(request, "DecidedAtUtc", optional: true);
        Column<DateTime?>(request, "CompletedAtUtc", optional: true);
        IntegerEnum<TopupRequestStatus>(request, "Status");
        MoneyColumns(request, "Amount", "Currency");
        Assert.Empty(request.GetForeignKeys());
        Indexes(request,
            new("IX_TopupRequests_TenantId_Status", "TenantId,Status"),
            new("IX_TopupRequests_InvoiceId", "InvoiceId"));
    }

    [Fact]
    public void WalletsAreUniqueByTenantAndCascadeToTransactions()
    {
        var wallet = Entity<Wallet>("Wallets");
        Column<string>(wallet, "TenantId", length: 64);
        Column<DateTime>(wallet, "CreatedAtUtc");
        Column<DateTime?>(wallet, "UpdatedAtUtc", optional: true);
        IntegerEnum<WalletStatus>(wallet, "Status");
        MoneyColumns(wallet, "Balance", "Currency");
        Excluded(wallet, "Currency");
        Children<WalletTransaction>(wallet, "Transactions", "_transactions", "WalletId");
        Indexes(wallet, new IndexShape("ux_wallets_tenantid", "TenantId", Unique: true));
    }

    [Fact]
    public void TransactionsUseAssignedIdsAndEnforceGlobalReferenceUniquenessOnlyForTopups()
    {
        var transaction = Entity<WalletTransaction>("WalletTransactions", ValueGenerated.Never);
        Column<Guid>(transaction, "WalletId");
        Column<string>(transaction, "TenantId", length: 64);
        Column<string>(transaction, "Description", length: 256);
        Column<string>(transaction, "ReferenceId", length: 128, optional: true);
        Column<DateTime>(transaction, "CreatedAtUtc");
        IntegerEnum<WalletTransactionKind>(transaction, "Kind");
        Assert.Equal(0, (int)WalletTransactionKind.Topup);
        MoneyColumns(transaction, "Amount", "Currency");
        Indexes(transaction,
            new("IX_WalletTransactions_WalletId_CreatedAtUtc", "WalletId,CreatedAtUtc"),
            new("IX_WalletTransactions_TenantId", "TenantId"),
            new("ux_wallet_transactions_topup_reference", "ReferenceId", true, "\"Kind\" = 0"));
    }

    [Fact]
    public void RatesUseARequiredFieldBackedJsonbColumnAndNamedQuotaKeys()
    {
        var field = RateField();
        Assert.Equal(PropertyAccessMode.Field, field.GetPropertyAccessMode());
        Assert.Equal("_overageRates", field.FieldInfo?.Name);
        Assert.Null(field.PropertyInfo);
        Assert.Equal("jsonb", field.GetColumnType());
        Assert.Equal("'{}'::jsonb", field.GetDefaultValueSql());
        var converter = RateConverter(field);
        var rates = new Rates
        {
            [QuotaResource.StorageBytes] = 0.00125m,
            [QuotaResource.ApiCalls] = 0m,
            [QuotaResource.ActiveFeatureFlags] = 17.50m,
            [QuotaResource.Users] = 3m
        };
        var encoded = Assert.IsType<string>(converter.ConvertToProvider(rates));
        Assert.Equal(JsonSerializer.Serialize(rates), encoded);
        var decoded = Assert.IsType<Rates>(converter.ConvertFromProvider(encoded));
        Assert.Equal(rates.ToArray(), decoded.ToArray());
        Assert.Equal("{}", converter.ConvertToProvider(new Rates()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t\r\n")]
    [InlineData("null")]
    [InlineData("{}")]
    public void EmptyRatePayloadsDecodeIntoIndependentEmptyMaps(string? json)
    {
        // EF bypasses converters for SQL null. Invoke the configured expression to cover its input contract.
        var read = RateConverter(RateField()).ConvertFromProviderExpression.Compile();
        var first = read(json!);
        Assert.Empty(first);
        Assert.NotSame(first, read(json!));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("{\"Users\":\"invalid\"}")]
    [InlineData("{\"UnknownResource\":1}")]
    public void InvalidRateDataPropagatesTheJsonError(string json)
    {
        var converter = RateConverter(RateField());
        Assert.ThrowsAny<JsonException>(() => converter.ConvertFromProvider(json));
    }

    [Fact]
    public void RateSnapshotsRetainTheKeyComparerAndCompareInEnumerationOrder()
    {
        var comparer = Assert.IsAssignableFrom<ValueComparer<Rates>>(RateField().GetValueComparer());
        var keyComparer = EqualityComparer<QuotaResource>.Create((left, right) => left == right, key => (int)key);
        var rates = new Rates(keyComparer) { [QuotaResource.Users] = 2m, [QuotaResource.ApiCalls] = 0.3m };
        var snapshot = Assert.IsType<Rates>(comparer.Snapshot(rates));
        Assert.NotSame(rates, snapshot);
        Assert.Same(keyComparer, snapshot.Comparer);
        Assert.Equal(rates.ToArray(), snapshot.ToArray());
        Assert.True(comparer.Equals(null, null));
        Assert.False(comparer.Equals(null, rates));
        Assert.False(comparer.Equals(rates, null));
        Assert.True(comparer.Equals(rates, rates));
        Assert.True(comparer.Equals(rates, snapshot));
        Assert.Equal(comparer.GetHashCode(rates), comparer.GetHashCode(snapshot));
        Assert.False(comparer.Equals(rates, new Rates(rates.Reverse())));
        rates[QuotaResource.Users] = 7m;
        Assert.Equal(2m, snapshot[QuotaResource.Users]);
        Assert.False(comparer.Equals(rates, snapshot));
        rates.Remove(QuotaResource.Users);
        Assert.False(comparer.Equals(rates, snapshot));
    }

    [Fact]
    public void RateHashesReflectBothKeysAndAmountsInTheObservedOrder()
    {
        var comparer = Assert.IsAssignableFrom<ValueComparer<Rates>>(RateField().GetValueComparer());
        int Hash(Rates rates) => comparer.GetHashCode(rates);

        // A collision on any one pair is valid. Vary each input across a series of dictionaries.
        var samples = Enumerable.Range(1, 16).Select(n => new Rates
        {
            [QuotaResource.Users] = n,
            [QuotaResource.ApiCalls] = n / 100m
        }).ToArray();
        Assert.Contains(samples, r => Hash(r) != Hash(new Rates(r.Reverse())));
        Assert.Contains(samples, r => Hash(r) != Hash(new Rates(r) { [QuotaResource.Users] = 0m }));
        Assert.Contains(samples, r => Hash(r) != Hash(new Rates(r) { [QuotaResource.ApiCalls] = 0m }));
        Assert.Contains(samples, r => Hash(r) != Hash(new Rates
        {
            [QuotaResource.StorageBytes] = r[QuotaResource.Users],
            [QuotaResource.ApiCalls] = r[QuotaResource.ApiCalls]
        }));
        Assert.Contains(samples, r => Hash(r) != Hash(new Rates
        {
            [QuotaResource.Users] = r[QuotaResource.Users],
            [QuotaResource.ActiveFeatureFlags] = r[QuotaResource.ApiCalls]
        }));
    }

    [Fact]
    public void ReloadedRatesStayCleanUntilEditedInPlace()
    {
        using var context = OpenModel();
        var converter = RateConverter(RateField());
        var restored = Assert.IsType<Rates>(converter.ConvertFromProvider("{\"Users\":2,\"ApiCalls\":0.75}"));
        var plan = BillingPlan.Create("test-plan", "Test plan", "OMR", 12m, restored);
        context.Attach(plan);
        var rates = context.Entry(plan).Property<Rates>("_overageRates");
        context.ChangeTracker.DetectChanges();
        Assert.False(rates.IsModified);
        Assert.Equal(restored.ToArray(), rates.CurrentValue.ToArray());
        rates.CurrentValue[QuotaResource.ApiCalls] = 0.5m;
        context.ChangeTracker.DetectChanges();
        Assert.True(rates.IsModified);
        Assert.Equal(0.75m, rates.OriginalValue[QuotaResource.ApiCalls]);
        context.ChangeTracker.AcceptAllChanges();
        Assert.True(rates.CurrentValue.Remove(QuotaResource.Users));
        context.ChangeTracker.DetectChanges();
        Assert.True(rates.IsModified);
        context.ChangeTracker.AcceptAllChanges();
        rates.CurrentValue = new Rates { [QuotaResource.StorageBytes] = 1.25m };
        context.ChangeTracker.DetectChanges();
        Assert.True(rates.IsModified);
        Assert.Equal(0.5m, rates.OriginalValue[QuotaResource.ApiCalls]);
    }

    private static BillingDbContext OpenModel() =>
        new(new DbContextOptionsBuilder<BillingDbContext>().UseNpgsql().Options);

    private static IEntityType Entity<T>(string table, ValueGenerated generation = ValueGenerated.OnAdd)
    {
        using var db = OpenModel();
        var entity = db.GetService<IDesignTimeModel>().Model.FindEntityType(typeof(T));
        Assert.NotNull(entity);
        Assert.Equal("billing", entity.GetSchema());
        Assert.Equal(table, entity.GetTableName());
        Assert.Empty(entity.GetDeclaredQueryFilters());
        var id = Column<Guid>(entity, "Id");
        Assert.Equal(generation, id.ValueGenerated);
        var key = Assert.Single(entity.GetKeys());
        Assert.Same(key, entity.FindPrimaryKey());
        Assert.Same(id, Assert.Single(key.Properties));
        Assert.Equal($"PK_{table}", key.GetName());
        Excluded(entity, "DomainEvents");
        return entity;
    }

    private static void Excluded(IEntityType entity, params string[] names)
    {
        foreach (var name in names)
        {
            Assert.Null(entity.FindProperty(name));
            Assert.Null(entity.FindNavigation(name));
            Assert.Null(entity.FindComplexProperty(name));
        }
    }

    private static IProperty Column<T>(IEntityType entity, string name, int? length = null,
        bool optional = false, string? column = null)
    {
        var property = entity.FindProperty(name);
        Assert.NotNull(property);
        Assert.Equal(typeof(T), property.ClrType);
        Assert.Equal(optional, property.IsNullable);
        Assert.Equal(length, property.GetMaxLength());
        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
        Assert.Equal(column ?? name, property.GetColumnName(table));
        return property;
    }

    private static IProperty IntegerEnum<T>(IEntityType entity, string name, bool optional = false)
    {
        var property = Column<T>(entity, name, optional: optional);
        Assert.Equal("integer", property.GetColumnType());
        var converter = property.GetTypeMapping().Converter;
        Assert.NotNull(converter);
        foreach (var member in Enum.GetValues(Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T)))
        {
            var number = Convert.ToInt32(member, CultureInfo.InvariantCulture);
            Assert.Equal(number, converter.ConvertToProvider(member));
            Assert.Equal(member, converter.ConvertFromProvider(number));
        }
        if (optional)
        {
            Assert.Null(converter.ConvertToProvider(null));
            Assert.Null(converter.ConvertFromProvider(null));
        }
        return property;
    }

    private static void DecimalColumn(IEntityType entity, string name, string? column = null)
    {
        var property = Column<decimal>(entity, name, column: column);
        Assert.Equal(18, property.GetPrecision());
        Assert.Equal(4, property.GetScale());
        Assert.Equal("numeric(18,4)", property.GetColumnType());
    }

    private static void MoneyColumns(IEntityType owner, string name, string currency, bool optional = false)
    {
        var navigation = owner.FindNavigation(name);
        Assert.NotNull(navigation);
        Assert.False(navigation.IsCollection);
        var ownership = navigation.ForeignKey;
        Assert.True(ownership.IsOwnership);
        Assert.True(ownership.IsUnique);
        Assert.True(ownership.IsRequired);
        Assert.Equal(!optional, ownership.IsRequiredDependent);
        var money = navigation.TargetEntityType;
        Assert.Equal(typeof(Money), money.ClrType);
        Assert.Equal(owner.GetSchema(), money.GetSchema());
        Assert.Equal(owner.GetTableName(), money.GetTableName());
        DecimalColumn(money, "Amount", name);
        var code = Column<string>(money, "Currency", length: 8, column: currency);
        Assert.False(code.TryGetDefaultValue(out _));
        Assert.Null(code.GetDefaultValueSql());

        // Both members are required for a present Money. The optional annual pair is nullable in SQL.
        var table = owner.Model.GetRelationalModel().FindTable(owner.GetTableName()!, owner.GetSchema());
        Assert.NotNull(table);
        Assert.Equal(optional, table.FindColumn(name)?.IsNullable);
        Assert.Equal(optional, table.FindColumn(currency)?.IsNullable);
    }

    private static void Children<T>(IEntityType parent, string name, string field, string foreignKey)
    {
        var navigation = parent.FindNavigation(name);
        Assert.NotNull(navigation);
        Assert.True(navigation.IsCollection);
        Assert.Equal(typeof(T), navigation.TargetEntityType.ClrType);
        Assert.Equal(PropertyAccessMode.Field, navigation.GetPropertyAccessMode());
        Assert.Equal(field, navigation.FieldInfo?.Name);
        Assert.Null(navigation.Inverse);
        var relationship = Assert.Single(navigation.TargetEntityType.GetForeignKeys());
        Assert.Same(relationship, navigation.ForeignKey);
        Assert.Same(parent.FindPrimaryKey(), relationship.PrincipalKey);
        Assert.Equal(foreignKey, Assert.Single(relationship.Properties).Name);
        Assert.True(relationship.IsRequired);
        Assert.Equal(DeleteBehavior.Cascade, relationship.DeleteBehavior);
    }

    private sealed record IndexShape(string Name, string Fields, bool Unique = false, string? Filter = null);

    private static void Indexes(IEntityType entity, params IndexShape[] expected)
    {
        var actual = entity.GetIndexes().Select(index => new IndexShape(index.GetDatabaseName()!,
            string.Join(",", index.Properties.Select(p => p.Name)), index.IsUnique, index.GetFilter()));
        Assert.Equal(expected.OrderBy(i => i.Name, StringComparer.Ordinal),
            actual.OrderBy(i => i.Name, StringComparer.Ordinal));
    }

    private static IProperty RateField() =>
        Column<Rates>(Entity<BillingPlan>("Plans"), "_overageRates", column: "OverageRates");

    private static ValueConverter<Rates, string> RateConverter(IProperty property) =>
        Assert.IsAssignableFrom<ValueConverter<Rates, string>>(property.GetValueConverter());
}
