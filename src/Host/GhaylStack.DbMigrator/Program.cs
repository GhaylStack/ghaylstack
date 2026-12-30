using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.DbMigrator.DemoSeed;
using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Web;
using GhaylStack.Framework.Web.Mediator;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Auditing;
using GhaylStack.Modules.Billing;
using GhaylStack.Modules.Catalog;
using GhaylStack.Modules.Chat;
using GhaylStack.Modules.Files;
using GhaylStack.Modules.Identity;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Services;
using GhaylStack.Modules.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Notifications;
using GhaylStack.Modules.Organizations;
using GhaylStack.Modules.Reporting;
using GhaylStack.Modules.Tickets;
using GhaylStack.Modules.Webhooks;
using GhaylStack.Modules.Workflows;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using RootTenant = GhaylStack.Framework.Shared.Multitenancy.MultitenancyConstants.Root;

namespace GhaylStack.DbMigrator;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (System.Reflection.Assembly.GetEntryAssembly() == typeof(Program).Assembly)
        {
            return Fail("Migration is unavailable in the isolated experiment.", "الترحيل غير متاح في التجربة المعزولة.");
        }

        try
        {
            var (command, settings) = MigratorCommand.Read(args);
            if (command.Help)
            {
                Console.WriteLine(MigratorText.Select(MigratorCommand.HelpText, MigratorCommand.ArabicHelp));
                return 0;
            }

            var builder = Configure(settings);
            string? connection = builder.Configuration["DatabaseOptions:ConnectionString"];
            if (string.IsNullOrWhiteSpace(connection))
            {
                return Fail("DatabaseOptions:ConnectionString is required.", "يجب تحديد DatabaseOptions:ConnectionString.");
            }

            var target = new NpgsqlConnectionStringBuilder(connection);
            if (string.IsNullOrWhiteSpace(target.Database) || string.IsNullOrWhiteSpace(target.Host))
            {
                return Fail("Specify the PostgreSQL host and database.", "حدّد خادم PostgreSQL واسم قاعدة البيانات.");
            }

            if (command.Command == "seed-demo")
            {
                DemoSeeder.RequireDevelopment(builder.Environment, builder.Configuration);
            }

            Register(builder);
            using var output = LoggerFactory.Create(logs => logs.AddSimpleConsole());
            using var host = builder.Build();
            await RunAsync(host, command, target, output.CreateLogger("GhaylStack.DbMigrator")).ConfigureAwait(false);
            if (command.Command != "list-pending")
            {
                Console.WriteLine(MigratorText.Select("Migration completed.", "اكتمل الترحيل."));
            }
            return 0;
        }
        catch (OperationCanceledException)
        {
            return Fail("Migration cancelled.", "أُلغيت عملية الترحيل.");
        }
        catch (MigrationRefusedException failure)
        {
            await Console.Error.WriteLineAsync(failure.Message).ConfigureAwait(false);
            return 1;
        }
        catch (Exception error) when (error is not (OutOfMemoryException or AccessViolationException or StackOverflowException))
        {
            // Provider, configuration and Identity exceptions may contain credentials or user data.
            return Fail(
                "Migration failed. Check command options, configuration and database access. See --help.",
                "تعذّر الترحيل. تحقق من الخيارات والإعدادات وصلاحية الوصول إلى قاعدة البيانات. راجع --help.");
        }
    }

    private static int Fail(string english, string arabic)
    {
        Console.Error.WriteLine(MigratorText.Select(english, arabic));
        return 1;
    }

    private static HostApplicationBuilder Configure(Dictionary<string, string?> settings)
    {
        string environment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT")
            ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? Environments.Production;
        if (environment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new MigrationRefusedException("Invalid environment name.", "اسم البيئة غير صالح.");
        }

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = environment,
            ContentRootPath = Directory.GetCurrentDirectory()
        });
        builder.Configuration
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .AddJsonFile($"appsettings.{environment}.json", optional: true, reloadOnChange: false)
            .AddEnvironmentVariables()
            .AddInMemoryCollection(settings);
        return builder;
    }

    private static void Register(HostApplicationBuilder builder)
    {
        // Startup validates JWT options even here. The ephemeral value cannot issue tokens in this host.
        var transient = new Dictionary<string, string?>();
        if (string.IsNullOrWhiteSpace(builder.Configuration["JwtOptions:SigningKey"]))
        {
            transient["JwtOptions:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        }

        if (string.IsNullOrWhiteSpace(builder.Configuration["JwtOptions:Issuer"]))
        {
            transient["JwtOptions:Issuer"] = "ghayl.local";
        }

        if (string.IsNullOrWhiteSpace(builder.Configuration["JwtOptions:Audience"]))
        {
            transient["JwtOptions:Audience"] = "ghayl.clients";
        }

        builder.Configuration.AddInMemoryCollection(transient);
        builder.AddGhaylPlatform(options =>
        {
            options.EnableCaching = true;
            options.EnableCors = false;
            options.EnableOpenApi = false;
            options.EnableOpenTelemetry = false;
            options.EnableJobs = false;
            options.EnableMailing = false;
            options.EnableSse = false;
            options.EnableRealtime = false;
            options.EnableQuotas = false;
            options.EnableFeatureFlags = false;
            options.EnableIdempotency = false;
        });

        Assembly[] modules =
        [
            typeof(IdentityModule).Assembly, typeof(MultitenancyModule).Assembly,
            typeof(OrganizationsModule).Assembly, typeof(WorkflowsModule).Assembly,
            typeof(ReportingModule).Assembly, typeof(AuditingModule).Assembly,
            typeof(BillingModule).Assembly, typeof(CatalogModule).Assembly,
            typeof(ChatModule).Assembly, typeof(FilesModule).Assembly,
            typeof(NotificationsModule).Assembly, typeof(TicketsModule).Assembly,
            typeof(WebhooksModule).Assembly
        ];

        var services = builder.Services;
        services.AddMediator(options => options.ServiceLifetime = ServiceLifetime.Scoped);
        services.EnableMediator(modules);
        services.AddEventingCore(builder.Configuration);
        builder.AddModules(modules);
        services.RemoveAll<IJobService>();
        services.AddSingleton<IJobService>(_ => new NoOpJobService());
        services.RemoveAll<ITokenService>();
        services.RemoveAll<TokenService>();
        services.AddSingleton<ITokenService>(_ => new TokenIssuanceDisabled());
        services.AddScoped(provider => new DemoSeeder(
            provider, provider.GetRequiredService<IConfiguration>(), provider.GetRequiredService<ILogger<DemoSeeder>>()));
        services.RemoveAll<IHostedService>();
        builder.Logging.ClearProviders();
    }

    private static async Task RunAsync(IHost host, MigratorCommand command, NpgsqlConnectionStringBuilder target, ILogger logger)
    {
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        CancellationToken cancellationToken = lifetime.ApplicationStopping;
        await host.StartAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await using var scope = host.Services.CreateAsyncScope();
            var catalog = scope.ServiceProvider.GetRequiredService<TenantDbContext>();
            string connection = target.ConnectionString;
            VerifyDestination(catalog, target);
            await PostgresMigratorLock.WaitForDatabaseAsync(connection, logger, cancellationToken).ConfigureAwait(false);
            await using var lease = await PostgresMigratorLock.AcquireAsync(connection, logger, cancellationToken).ConfigureAwait(false);
            bool absent = PostgresMigratorLock.IsMissing(lease);
            if (command.Command == "list-pending")
            {
                await ListAsync(catalog, command, absent, cancellationToken).ConfigureAwait(false);
                return;
            }

            if (absent && command.Tenant is { } requested && !Matches(RootTenant.Id, requested))
            {
                throw MissingTenant();
            }

            await using var created = absent
                ? await ProvisionAsync(catalog, target, logger, cancellationToken).ConfigureAwait(false)
                : null;
            await CheckIdentityAsync(target, logger, cancellationToken).ConfigureAwait(false);
            var checks = new UpgradeChecks(target);
            await checks.VerifyPlatformAsync(command.CatalogOnly, complete: false, cancellationToken)
                .ConfigureAwait(false);
            await ApplyAsync(scope.ServiceProvider, catalog, command, checks, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await host.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private static void VerifyDestination(TenantDbContext catalog, NpgsqlConnectionStringBuilder target)
    {
        var resolved = new NpgsqlConnectionStringBuilder(catalog.Database.GetDbConnection().ConnectionString);
        if (!Matches(resolved.Host, target.Host) || resolved.Port != target.Port || resolved.Database != target.Database)
        {
            throw new MigrationRefusedException("The catalog target differs from the configuration.", "وجهة السجل لا تطابق الإعدادات.");
        }
    }

    private static async Task<IAsyncDisposable> ProvisionAsync(
        TenantDbContext catalog, NpgsqlConnectionStringBuilder target, ILogger logger, CancellationToken cancellationToken)
    {
        // Serialize the initial create through the maintenance database, then transfer to the target lock.
        var maintenance = new NpgsqlConnectionStringBuilder(target.ConnectionString) { Database = "postgres" };
        await using var gate = await PostgresMigratorLock.AcquireAsync(
            maintenance.ConnectionString, logger, cancellationToken).ConfigureAwait(false);
        if (PostgresMigratorLock.IsMissing(gate))
        {
            throw new MigrationRefusedException("The provisioning lock is unavailable.", "تعذّر الحصول على قفل التجهيز.");
        }

        var creator = catalog.GetService<IRelationalDatabaseCreator>();
        if (!await creator.ExistsAsync(cancellationToken).ConfigureAwait(false))
        {
            await creator.CreateAsync(cancellationToken).ConfigureAwait(false);
        }

        var lease = await PostgresMigratorLock.AcquireAsync(target.ConnectionString, logger, cancellationToken).ConfigureAwait(false);
        if (!PostgresMigratorLock.IsMissing(lease))
        {
            return lease;
        }

        await lease.DisposeAsync().ConfigureAwait(false);
        throw new MigrationRefusedException("The new catalog is unavailable.", "تعذّر الوصول إلى السجل الجديد.");
    }

    private static async Task CheckIdentityAsync(
        NpgsqlConnectionStringBuilder target, ILogger logger, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(target.ConnectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var check = new NpgsqlCommand("SELECT current_database(), session_user", connection);
        check.CommandTimeout = 5;
        await using var result = await check.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        if (!await result.ReadAsync(cancellationToken).ConfigureAwait(false)
            || !string.Equals(result.GetString(0), target.Database, StringComparison.Ordinal)
            || (!string.IsNullOrWhiteSpace(target.Username)
                && !string.Equals(result.GetString(1), target.Username, StringComparison.Ordinal)))
        {
            throw new MigrationRefusedException("Catalog identity mismatch.", "هوية قاعدة البيانات لا تطابق الإعدادات.");
        }

        MigratorText.Report(logger, "Verified the configured catalog identity.", "تم التحقق من هوية قاعدة البيانات المحددة.");
    }

    private static async Task ListAsync(
        TenantDbContext catalog, MigratorCommand command, bool absent, CancellationToken cancellationToken)
    {
        var migrations = absent
            ? catalog.Database.GetMigrations()
            : await catalog.Database.GetPendingMigrationsAsync(cancellationToken).ConfigureAwait(false);
        string[] names = migrations.ToArray();
        Console.WriteLine(MigratorText.Select($"Pending catalog migrations: {names.Length}", $"ترحيلات السجل المعلقة: {names.Length}"));
        foreach (string name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Console.WriteLine(name);
        }

        if (command.CatalogOnly || absent)
        {
            return;
        }

        var tenants = await ReadTenantsAsync(catalog, cancellationToken).ConfigureAwait(false);
        if (tenants is null)
        {
            return;
        }

        foreach (string id in SelectTenants(tenants, command.Tenant).Select(item => item.Id))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Console.WriteLine(MigratorText.Select(
                $"{id}: module initializers evaluate tenant migrations during apply.",
                $"{id}: تفحص مهيئات الوحدات ترحيلات المستأجر عند التنفيذ."));
        }
    }

    private static async Task ApplyAsync(
        IServiceProvider services, TenantDbContext catalog, MigratorCommand command,
        UpgradeChecks checks, CancellationToken cancellationToken)
    {
        if (command.Command is not ("apply" or "seed" or "seed-demo"))
        {
            throw new MigrationRefusedException("Unknown operation.", "عملية غير معروفة.");
        }

        if (command.Tenant is not null || command.Command == "seed-demo")
        {
            var before = await ReadTenantsAsync(catalog, cancellationToken).ConfigureAwait(false) ?? [];
            if (command.Command == "seed-demo")
            {
                DemoSeeder.VerifyInstallation(before);
            }
            else if (!Matches(command.Tenant, RootTenant.Id) || before.Any(item => Matches(item.Id, RootTenant.Id)))
            {
                _ = SelectTenants(before, command.Tenant);
            }
        }

        await catalog.Database.MigrateAsync(cancellationToken).ConfigureAwait(false);
        await checks.VerifyCatalogAsync(cancellationToken).ConfigureAwait(false);
        var tenants = await catalog.TenantInfo.AsNoTracking().OrderBy(item => item.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (command.Command == "seed-demo")
        {
            DemoSeeder.VerifyInstallation(tenants);
        }

        if (!tenants.Any(tenant => Matches(tenant.Id, RootTenant.Id)))
        {
            // Construction sets the initial state. The root cannot transition through Activate or Deactivate.
            var root = new AppTenantInfo(RootTenant.Id, RootTenant.Name, null, RootTenant.EmailAddress, RootTenant.Issuer);
            root.SetValidity(DateTime.UtcNow.AddYears(1));
            catalog.TenantInfo.Add(root);
            await catalog.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            tenants.Add(root);
        }

        if (command.CatalogOnly)
        {
            return;
        }

        if (command.Command == "seed-demo")
        {
            await checks.VerifyPlatformAsync(catalogOnly: false, complete: true, cancellationToken).ConfigureAwait(false);
            await services.GetRequiredService<DemoSeeder>().RunAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        var selection = SelectTenants(tenants, command.Tenant);
        await checks.VerifySelectionAsync(selection, command.Command == "seed", cancellationToken).ConfigureAwait(false);
        foreach (var tenant in selection)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using var scope = services.CreateAsyncScope();
            var operations = scope.ServiceProvider.GetRequiredService<ITenantService>();
            if (command.Command == "apply")
            {
                await operations.MigrateTenantAsync(tenant, cancellationToken).ConfigureAwait(false);
                await checks.VerifyAppliedAsync(tenant, cancellationToken).ConfigureAwait(false);
                // Opt-in receipts are operator data. They deliberately omit names, addresses and connection details.
                if (services.GetRequiredService<IConfiguration>().GetValue<bool>("Migration:TenantReceipts"))
                {
                    string digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(tenant.Id)));
                    Console.WriteLine($"tenant-applied sha256={digest}");
                }
            }

            if (command.Command == "seed" || command.SeedAfter)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await operations.SeedTenantAsync(tenant, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task<List<AppTenantInfo>?> ReadTenantsAsync(TenantDbContext catalog, CancellationToken cancellationToken)
    {
        try
        {
            return await catalog.TenantInfo.AsNoTracking().OrderBy(item => item.Id)
                .ToListAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.UndefinedTable)
        {
            // The first catalog migration has not created the tenant table yet.
            return null;
        }
    }

    private static List<AppTenantInfo> SelectTenants(List<AppTenantInfo> tenants, string? selection)
    {
        if (selection is null)
        {
            return tenants;
        }

        var matches = tenants.Where(item => Matches(item.Id, selection)).Take(2).ToList();
        return matches.Count == 1 ? matches : throw MissingTenant();
    }

    private static MigrationRefusedException MissingTenant() => new(
        "The selected tenant is missing or ambiguous.", "المستأجر المحدد غير موجود أو يتطابق مع أكثر من سجل.");

    private static bool Matches(string? first, string? second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private sealed class TokenIssuanceDisabled : ITokenService
    {
        public Task<TokenResponse> IssueAsync(
            string subject, IEnumerable<Claim> claims, string? tenant = null, CancellationToken ct = default) =>
            throw Disabled();

        public Task<(string AccessToken, DateTime ExpiresAtUtc)> IssueAccessOnlyAsync(
            string subject, IEnumerable<Claim> claims, TimeSpan? lifetime = null, CancellationToken ct = default) =>
            throw Disabled();

        private static InvalidOperationException Disabled() => new(MigratorText.Select(
            "The migrator cannot issue tokens.", "لا تملك أداة الترحيل صلاحية إصدار الرموز."));
    }
}

internal sealed class MigrationRefusedException : InvalidOperationException
{
    public MigrationRefusedException()
        : this("Migration refused.", "رُفض الترحيل.") { }

    public MigrationRefusedException(string message) : base(message) { }

    public MigrationRefusedException(string message, Exception innerException)
        : base(message, innerException) { }

    internal MigrationRefusedException(string english, string arabic)
        : this(MigratorText.Select(english, arabic)) { }
}
