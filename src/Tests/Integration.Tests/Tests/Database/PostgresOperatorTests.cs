using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.PostgresSchema;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace GhaylStack.Integration.Tests.Database;

[SuppressMessage("Reliability", "CA2007:Consider calling ConfigureAwait on the awaited task",
    Justification = "Preserve the xUnit test runner synchronization context throughout each case.")]
public sealed class PostgresOperatorTests(PostgresOperatorCluster cluster) : IClassFixture<PostgresOperatorCluster>
{
    private const string Audit = "AuditDbContext";
    private const string Catalog = "CatalogDbContext";
    private const string Webhook = "WebhookDbContext";
    private const string Tenant = "TenantDbContext";
    private const string Billing = "BillingDbContext";

    private sealed record Owner(string Name, params string[] Ids);
    private sealed record Applied(string Id, string Version);

    // The compatibility contract is independent of EF discovery. Exercise the catalog
    // and billing stages first, then provision Eventing before retiring Identity stores.
    private static readonly Owner[] Plan =
    [
        new(Tenant,
            "20251203034638_Add Multitenancy",
            "20251204082748_Update Multitenancy",
            "20251212100109_AddTenantTheme",
            "20251212152839_IncreaseTenantThemeUrlLength",
            "20260420132856_AddTenantQuotas",
            "20260528151105_AddTenantExpiryNotices"),
        new(Billing,
            "20260420140335_InitialBilling",
            "20260528071320_BillingPlanIntervalAndInvoicePurpose",
            "20260625190639_WhatsAppWalletTopup",
            "20260625205720_WalletTopupCreditUniqueIndex",
            "20260626155932_TopupRequestMoneyValueObject",
            "20260701063312_BillingMoneyValueObjectAdoption"),
        new("EventingDbContext",
            "20260807062955_EventingSchema",
            "20260807073222_OutboxClaimLease"),
        new("IdentityDbContext",
            "20251222232937_Initial",
            "20251223002642_SessionManagement",
            "20251223042602_UserGroups",
            "20260403185357_SyncModel",
            "20260517022531_ImpersonationGrants",
            "20260517105546_IdentityTenantIsolation",
            "20260711220711_OutboxNextRetryAt",
            "20260807063015_DropIdentityOutbox",
            "20260918053951_AddUserLocale",
            "20261103170127_AddRoleClaimsUniqueIndex",
            "20261202145917_MobileSessionDevice"),
        new(Audit,
            "20251203033647_Add Audits",
            "20260403185410_SyncModel",
            "20260430110124_HardenAuditIndexes"),
        new(Catalog,
            "20260430033202_InitialCatalog",
            "20260430033849_AddCategories",
            "20260430034535_AddProducts",
            "20260430103838_AddSoftDelete",
            "20260512142004_AddProductImages",
            "20260512144952_ProductImageValueGenerationNever",
            "20260512162229_DropProductImagesThumbnailUniqueIndex",
            "20260517105359_CatalogTenantIsolation",
            "20260626195522_CatalogMoneyValueObject",
            "20260930050256_ProductImageFileAssetIdIndex"),
        new("ChatDbContext",
            "20260512193158_InitialChat",
            "20260512205427_AddMessageMentions",
            "20260512210921_AddMessageReactions",
            "20260512211141_AddMessagesFullTextSearch",
            "20260513115215_AddMessagePinning",
            "20260517105429_ChatTenantIsolation",
            "20260612201021_DropChannelMemberIsMuted"),
        new("FilesDbContext",
            "20260512080750_CreateFileAssets",
            "20260517105451_FilesTenantIsolation",
            "20260930051517_FileAssetLegacyKeyIndex"),
        new("NotificationsDbContext",
            "20260512204534_InitialNotifications",
            "20260517105440_NotificationsTenantIsolation"),
        new("OrganizationsDbContext",
            "20261202095925_InitialOrganizations"),
        new("TicketsDbContext",
            "20260430102356_InitialTickets",
            "20260430103849_AddSoftDelete",
            "20260517105416_TicketsTenantIsolation",
            "20261202122409_TicketServiceLevels"),
        new(Webhook,
            "20260403090248_InitialWebhooks",
            "20260424165422_WebhooksMultiTenant",
            "20260624152035_RenameWebhookSecretHashToProtectedSecret"),
        new("WorkflowsDbContext",
            "20261202110440_InitialWorkflows"),
    ];

    private static readonly Dictionary<string, Type> Contexts = typeof(PostgresScript).Assembly.GetTypes()
        .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(ModelSnapshot)))
        .Select(snapshot => snapshot.GetCustomAttribute<DbContextAttribute>(inherit: false)?.ContextType
            ?? throw new InvalidOperationException("Every migration snapshot must declare its DbContext."))
        .ToDictionary(type => type.Name, StringComparer.Ordinal);

    private const string InsertSubscription = """
        INSERT INTO webhooks."Subscriptions"
            ("Id", "TenantId", "Url", "EventsCsv", "ProtectedSecret", "IsActive", "CreatedAtUtc")
        VALUES (gen_random_uuid(), 'tenant-a', 'https://example.invalid/hook', 'fixture.created',
                'opaque-test-value', true, CURRENT_TIMESTAMP);
        """;

    private const string Subscriptions = """
        SELECT jsonb_agg(s ORDER BY s."Id")::text FROM webhooks."Subscriptions" AS s
        """;

    private const string AuditRecords = """
        SELECT jsonb_agg(a ORDER BY a."Id")::text FROM audit."AuditRecords" AS a
        """;

    private const string InsertAudit = """
        INSERT INTO audit."AuditRecords"
            ("Id", "TenantId", "OccurredAtUtc", "ReceivedAtUtc", "Tags", "EventType", "Severity", "PayloadJson")
        VALUES (gen_random_uuid(), 'tenant-b', CURRENT_TIMESTAMP, CURRENT_TIMESTAMP, 0, 1, 2,
                '{"fixture":"retained"}'::jsonb);
        """;

    [Theory(Timeout = 240_000)]
    [InlineData(false, 59, 58)]
    [InlineData(true, 47, 45)]
    public async Task Complete_install_and_replay_preserve_exact_routed_history_and_data(
        bool dedicated, int expectedHistory, int expectedTables)
    {
        Assert.Equal(Plan.Select(owner => owner.Name).Order(StringComparer.Ordinal),
            Contexts.Keys.Order(StringComparer.Ordinal));
        await using var db = await cluster.OpenDatabaseAsync(TestContext.Current.CancellationToken);

        await InspectAsync(db, dedicated);
        await Assert.ThrowsAsync<InvalidOperationException>(() => InspectAsync(db, dedicated, complete: true));
        Assert.True(await ScalarAsync<bool>(db, """
            SELECT to_regclass('public."__EFMigrationsHistory"') IS NULL
            """));

        var expected = new List<string>();
        var scripts = new List<string>();
        foreach (var owner in Plan)
        {
            if (dedicated && owner.Name is Tenant or Billing)
            {
                continue;
            }

            await using var model = OpenModel(owner.Name);
            Assert.Equal(owner.Ids, model.Database.GetMigrations());
            var script = PostgresScript.Export(model);
            scripts.Add(script);
            await ExecuteAsync(db, script);
            expected.AddRange(owner.Ids);
            await AssertHistoryAsync(db, expected);

            if (owner.Name == Tenant)
            {
                await InspectAsync(db, catalogOnly: true, complete: true);
            }
            else if (owner.Name == Billing)
            {
                await InspectAsync(db);
            }
        }

        await InspectAsync(db, dedicated, complete: true);
        // A dedicated installation is missing platform owners. A platform database
        // contains histories that must never be admitted on a dedicated tenant.
        await Assert.ThrowsAsync<InvalidOperationException>(() => InspectAsync(db, !dedicated, complete: true));
        Assert.Equal(expectedHistory, await ScalarAsync<int>(db, """
            SELECT count(*)::int FROM public."__EFMigrationsHistory"
            """));
        Assert.Equal(expectedTables, await ScalarAsync<int>(db, """
            SELECT count(*)::int FROM pg_catalog.pg_tables
            WHERE schemaname IN ('audit', 'billing', 'catalog', 'chat', 'files', 'framework', 'identity',
                'notifications', 'organizations', 'tenant', 'tickets', 'webhooks', 'workflows')
            """));

        await ExecuteAsync(db, InsertSubscription);
        var before = await HistoryAsync(db);
        var subscription = await ScalarAsync<string>(db, Subscriptions);
        foreach (var script in scripts)
        {
            await ExecuteAsync(db, script);
        }

        await InspectAsync(db, dedicated, complete: true);
        Assert.Equal(before, await HistoryAsync(db));
        Assert.Equal(subscription, await ScalarAsync<string>(db, Subscriptions));
    }

    [Fact(Timeout = 120_000)]
    public async Task Empty_rollback_removes_only_the_selected_owner_and_can_be_replayed()
    {
        await using var db = await cluster.OpenDatabaseAsync(TestContext.Current.CancellationToken);
        await using var audit = OpenModel(Audit);
        await using var webhook = OpenModel(Webhook);
        await ExecuteAsync(db, PostgresScript.Export(audit));
        await ExecuteAsync(db, InsertAudit);
        var auditHistory = await HistoryAsync(db);
        var auditData = await ScalarAsync<string>(db, AuditRecords);

        var forward = PostgresScript.Export(webhook);
        var reverse = PostgresScript.Export(webhook, reverse: true);
        await ExecuteAsync(db, forward);
        var complete = await AssertHistoryAsync(db, HistoryOf(Audit).Concat(HistoryOf(Webhook)));
        await ExecuteAsync(db, reverse);
        await ExecuteAsync(db, reverse);
        await InspectAsync(db);
        Assert.True(await ScalarAsync<bool>(db, """
            SELECT to_regclass('webhooks."Subscriptions"') IS NULL
               AND to_regclass('webhooks."Deliveries"') IS NULL
            """));
        Assert.Equal(auditHistory, await HistoryAsync(db));
        Assert.Equal(auditData, await ScalarAsync<string>(db, AuditRecords));

        await ExecuteAsync(db, forward);
        await InspectAsync(db);
        Assert.Equal(complete, await HistoryAsync(db));
        Assert.Equal(auditData, await ScalarAsync<string>(db, AuditRecords));
    }

    [Fact(Timeout = 120_000)]
    public async Task Populated_rollback_refuses_before_the_first_webhook_column_rename()
    {
        await using var db = await cluster.OpenDatabaseAsync(TestContext.Current.CancellationToken);
        await using var webhook = OpenModel(Webhook);
        await ExecuteAsync(db, PostgresScript.Export(webhook));
        await ExecuteAsync(db, InsertSubscription);
        await InspectAsync(db);
        var before = await AssertHistoryAsync(db, HistoryOf(Webhook));
        var subscription = await ScalarAsync<string>(db, Subscriptions);

        await AssertRefusedAsync(db, PostgresScript.Export(webhook, reverse: true), "Owner contains data");
        Assert.Equal(before, await HistoryAsync(db));
        Assert.Equal(subscription, await ScalarAsync<string>(db, Subscriptions));
        Assert.Equal("opaque-test-value", await ScalarAsync<string>(db, """
            SELECT "ProtectedSecret" FROM webhooks."Subscriptions"
            """));
        await InspectAsync(db);
    }

    [Fact(Timeout = 120_000)]
    public async Task Completed_owner_still_checks_physical_drift_before_replay()
    {
        await using var db = await cluster.OpenDatabaseAsync(TestContext.Current.CancellationToken);
        await using var audit = OpenModel(Audit);
        var script = PostgresScript.Export(audit);
        await ExecuteAsync(db, script);
        await ExecuteAsync(db, InsertAudit);
        await InspectAsync(db);
        await ExecuteAsync(db, """
            ALTER TABLE audit."AuditRecords" ADD COLUMN "Unmanaged" text NOT NULL DEFAULT 'keep-me';
            """);
        var before = await AssertHistoryAsync(db, HistoryOf(Audit));
        var data = await ScalarAsync<string>(db, AuditRecords);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => InspectAsync(db));
        Assert.Contains(Audit, error.Message, StringComparison.Ordinal);
        await AssertRefusedAsync(db, script);
        Assert.Equal(before, await HistoryAsync(db));
        Assert.Equal(data, await ScalarAsync<string>(db, AuditRecords));

        await ExecuteAsync(db, """ALTER TABLE audit."AuditRecords" DROP COLUMN "Unmanaged";""");
        await InspectAsync(db);
        await ExecuteAsync(db, script);
        Assert.Equal(before, await HistoryAsync(db));
    }

    [Fact(Timeout = 120_000)]
    public async Task Ambiguous_catalog_ownership_stops_the_upgrade_before_image_conversion()
    {
        await using var db = await cluster.OpenDatabaseAsync(TestContext.Current.CancellationToken);
        await using var catalog = OpenModel(Catalog);
        var prefix = HistoryOf(Catalog)[..4];
        await ExecuteAsync(db, catalog.GetService<IMigrator>().GenerateScript("0", prefix[^1]));
        await InspectAsync(db);
        await ExecuteAsync(db, """
            WITH brand AS (
                INSERT INTO catalog."Brands" ("Id", "Name", "Slug", "CreatedAtUtc")
                VALUES (gen_random_uuid(), 'Brand', 'brand', CURRENT_TIMESTAMP) RETURNING "Id"
            ), category AS (
                INSERT INTO catalog."Categories" ("Id", "Name", "Slug", "CreatedAtUtc")
                VALUES (gen_random_uuid(), 'Category', 'category', CURRENT_TIMESTAMP) RETURNING "Id"
            )
            INSERT INTO catalog."Products"
                ("Id", "Sku", "Name", "Slug", "BrandId", "CategoryId", "PriceAmount", "PriceCurrency",
                 "Stock", "IsActive", "ImageUrl", "CreatedAtUtc")
            SELECT gen_random_uuid(), 'SKU-1', 'Product', 'product', brand."Id", category."Id",
                   12.3456, 'USD', 3, true, '  https://example.invalid/image  ', CURRENT_TIMESTAMP
            FROM brand CROSS JOIN category;
            """);
        const string records = """
            SELECT jsonb_build_array(
                (SELECT jsonb_agg(b ORDER BY b."Id") FROM catalog."Brands" b),
                (SELECT jsonb_agg(c ORDER BY c."Id") FROM catalog."Categories" c),
                (SELECT jsonb_agg(p ORDER BY p."Id") FROM catalog."Products" p))::text
            """;
        var before = await AssertHistoryAsync(db, prefix);
        var data = await ScalarAsync<string>(db, records);
        Assert.Contains("  https://example.invalid/image  ", data, StringComparison.Ordinal);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => InspectAsync(db));
        Assert.Contains(Catalog, error.Message, StringComparison.Ordinal);
        await AssertRefusedAsync(db, PostgresScript.Export(catalog), "offline reconciliation");
        Assert.Equal(before, await HistoryAsync(db));
        Assert.Equal(data, await ScalarAsync<string>(db, records));
        Assert.True(await ScalarAsync<bool>(db, """
            SELECT to_regclass('catalog."ProductImages"') IS NULL
                AND NOT EXISTS (SELECT FROM information_schema.columns
                                WHERE table_schema = 'catalog' AND column_name = 'TenantId')
            """));
    }

    [Fact(Timeout = 120_000)]
    public async Task Renamed_history_key_blocks_inspection_and_replay_without_changing_data()
    {
        await using var db = await cluster.OpenDatabaseAsync(TestContext.Current.CancellationToken);
        await using var audit = OpenModel(Audit);
        var script = PostgresScript.Export(audit);
        await ExecuteAsync(db, script);
        await ExecuteAsync(db, InsertAudit);
        await InspectAsync(db);
        var before = await AssertHistoryAsync(db, HistoryOf(Audit));
        var data = await ScalarAsync<string>(db, AuditRecords);
        await ExecuteAsync(db, """
            ALTER TABLE public."__EFMigrationsHistory"
                RENAME CONSTRAINT "PK___EFMigrationsHistory" TO "UnrecognizedHistoryKey";
            """);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => InspectAsync(db));
        Assert.Contains("history", error.Message, StringComparison.OrdinalIgnoreCase);
        await AssertRefusedAsync(db, script, "Invalid history target");
        Assert.Equal(before, await HistoryAsync(db));
        Assert.Equal(data, await ScalarAsync<string>(db, AuditRecords));
    }

    [Fact(Timeout = 120_000)]
    public async Task Inspection_and_both_script_directions_reject_a_second_history_outside_the_search_path()
    {
        await using var db = await cluster.OpenDatabaseAsync(TestContext.Current.CancellationToken);
        await using var audit = OpenModel(Audit);
        await ExecuteAsync(db, PostgresScript.Export(audit));
        await InspectAsync(db);
        var before = await AssertHistoryAsync(db, HistoryOf(Audit));
        await ExecuteAsync(db, """
            CREATE SCHEMA alternate;
            CREATE TABLE alternate."__EFMigrationsHistory" (LIKE public."__EFMigrationsHistory" INCLUDING ALL);
            """);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => InspectAsync(db));
        Assert.Contains("history", error.Message, StringComparison.OrdinalIgnoreCase);
        await AssertRefusedAsync(db, PostgresScript.Export(audit), "Ambiguous migration history");
        await AssertRefusedAsync(db, PostgresScript.Export(audit, reverse: true), "Ambiguous migration history");
        Assert.Equal(before, await HistoryAsync(db));
        Assert.True(await ScalarAsync<bool>(db, """
            SELECT NOT EXISTS (SELECT FROM alternate."__EFMigrationsHistory")
            """));
    }

    private static string[] HistoryOf(string name) => Plan.Single(owner => owner.Name == name).Ids;

    private static Task InspectAsync(NpgsqlConnection db, bool dedicated = false, bool catalogOnly = false,
        bool complete = false) =>
        PostgresInspection.VerifyAsync(db, dedicated, catalogOnly, complete, TestContext.Current.CancellationToken);

    private static async Task AssertRefusedAsync(NpgsqlConnection db, string script, string? reason = null)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db, script));
        Assert.Equal(PostgresErrorCodes.RaiseException, failure.SqlState);
        if (reason is not null)
        {
            Assert.Contains(reason, failure.MessageText, StringComparison.Ordinal);
        }
    }

    private static async Task<Applied[]> AssertHistoryAsync(NpgsqlConnection db, IEnumerable<string> expected)
    {
        var rows = await HistoryAsync(db);
        Assert.Equal(expected.Order(StringComparer.Ordinal), rows.Select(row => row.Id));
        Assert.All(rows, row => Assert.False(string.IsNullOrWhiteSpace(row.Version)));
        return rows;
    }

    private static async Task<Applied[]> HistoryAsync(NpgsqlConnection db)
    {
        var token = TestContext.Current.CancellationToken;
        await using var command = new NpgsqlCommand("""
            SELECT "MigrationId", "ProductVersion" FROM public."__EFMigrationsHistory"
            ORDER BY "MigrationId" COLLATE pg_catalog."C"
            """, db);
        await using var reader = await command.ExecuteReaderAsync(token);
        var rows = new List<Applied>();
        while (await reader.ReadAsync(token))
        {
            rows.Add(new Applied(reader.GetString(0), reader.GetString(1)));
        }

        return rows.ToArray();
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "Only static fixture statements and scripts generated from the compiled migration assembly.")]
    private static NpgsqlCommand Command(NpgsqlConnection db, string sql) => new(sql, db) { CommandTimeout = 60 };

    private static async Task ExecuteAsync(NpgsqlConnection db, string sql)
    {
        await using var command = Command(db, sql);
        await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection db, string sql)
    {
        await using var command = Command(db, sql);
        return Assert.IsType<T>(await command.ExecuteScalarAsync(TestContext.Current.CancellationToken));
    }

    // Build the production models without a connection. Only the fixture opens a database.
    private static DbContext OpenModel(string name)
    {
        var type = Contexts[name];
        var assembly = typeof(PostgresScript).Assembly.GetName().Name!;
        var options = (DbContextOptionsBuilder)Activator.CreateInstance(
            typeof(DbContextOptionsBuilder<>).MakeGenericType(type))!;
        options.UseNpgsql(provider => provider.MigrationsAssembly(assembly));
        if (type.GetConstructors().Single().GetParameters().Length == 1)
        {
            return (DbContext)Activator.CreateInstance(type, options.Options)!;
        }

        var accessor = new StaticMultiTenantContextAccessor<AppTenantInfo>(
            new AppTenantInfo("tenant-a", "tenant-a") { IsActive = true });
        var settings = Options.Create(new DatabaseOptions { MigrationsAssembly = assembly });
        return (DbContext)Activator.CreateInstance(type, accessor, options.Options, settings, new ModelHost())!;
    }

    private sealed class ModelHost : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "OperatorTests";
        public string ApplicationName { get; set; } = nameof(PostgresOperatorTests);
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

/// <summary>Share one transient cluster across the class and isolate every case in its own database.</summary>
[SuppressMessage("Reliability", "CA2007:Consider calling ConfigureAwait on the awaited task",
    Justification = "The fixture shares its caller's xUnit test runner synchronization context.")]
public sealed class PostgresOperatorCluster : IAsyncLifetime
{
    private readonly PostgreSqlContainer server = new PostgreSqlBuilder(
        Environment.GetEnvironmentVariable("GN_TEST_POSTGRES_IMAGE") ?? "postgres:18.7-alpine")
        .WithUsername("operator_" + RandomNumberGenerator.GetHexString(16, lowercase: true))
        .WithPassword(RandomNumberGenerator.GetHexString(64))
        .WithDatabase("operator_control")
        .WithEnvironment("POSTGRES_INITDB_ARGS", "--encoding=UTF8 --locale=C --locale-provider=icu --icu-locale=en-US-u-ka-shifted")
        .WithCleanUp(true)
        .Build();

    public async ValueTask InitializeAsync()
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        budget.CancelAfter(TimeSpan.FromMinutes(3));
        await server.StartAsync(budget.Token);
    }

    [SuppressMessage("Security", "CA2100:Review SQL queries for security vulnerabilities",
        Justification = "The database identifier is a constant prefix and a locally generated unhyphenated GUID.")]
    internal async Task<NpgsqlConnection> OpenDatabaseAsync(CancellationToken token)
    {
        var settings = new NpgsqlConnectionStringBuilder(server.GetConnectionString()) { Pooling = false };
        await using var control = new NpgsqlConnection(settings.ConnectionString);
        await control.OpenAsync(token);
        var name = $"operator_{Guid.NewGuid():N}";
        await using var create = new NpgsqlCommand($"CREATE DATABASE {name}", control);
        await create.ExecuteNonQueryAsync(token);

        settings.Database = name;
        var db = new NpgsqlConnection(settings.ConnectionString);
        try
        {
            await db.OpenAsync(token);
            await using var verify = new NpgsqlCommand("""
                SELECT current_setting('server_version_num') = '180007'
                   AND pg_encoding_to_char(encoding) = 'UTF8' AND datlocprovider = 'i'
                   AND datlocale = 'en-US-u-ka-shifted'
                FROM pg_catalog.pg_database WHERE datname = current_database()
                """, db);
            Assert.True(await verify.ExecuteScalarAsync(token) is true,
                "Expected PostgreSQL 18.7 with UTF8 and the configured ICU locale.");
            return db;
        }
        catch
        {
            await db.DisposeAsync();
            throw;
        }
    }

    public ValueTask DisposeAsync() => server.DisposeAsync();
}
