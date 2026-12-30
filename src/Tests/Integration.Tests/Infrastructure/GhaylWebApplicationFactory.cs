using Amazon.S3;
using Amazon.S3.Model;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Mailing;
using GhaylStack.Framework.Mailing.Services;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Multitenancy;
using Microsoft.AspNetCore.WebUtilities;
using System.Text;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Auditing;
using GhaylStack.Modules.Files.Services;
using GhaylStack.Modules.Files.Services.Scanning;
using Hangfire;
using Hangfire.InMemory;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Testcontainers.PostgreSql;

namespace Integration.Tests.Infrastructure;

public sealed class GhaylWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    internal const string S3AccessKey = "rustfsadmin";
    internal const string S3SecretKey = "rustfsadmin";
    internal const string S3Bucket = "ghayl-integration-test-uploads";
    internal ushort? ScannerPort { get; init; }

    /// <summary>The shared host's Hangfire storage; see <see cref="PrimaryHostStaticsRestorer"/>.</summary>
    internal static JobStorage? PrimaryJobStorage { get; private set; }

    /// <summary>The shared host's audit configurator; see <see cref="PrimaryHostStaticsRestorer"/>.</summary>
    internal static AuditingConfigurator? PrimaryAuditingConfigurator { get; private set; }

    private static readonly SemaphoreSlim _migrationLock = new(1, 1);
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder(
        Environment.GetEnvironmentVariable("GN_TEST_POSTGRES_IMAGE") ?? "postgres:18.7-alpine")
        .WithEnvironment("POSTGRES_INITDB_ARGS", "--encoding=UTF8 --locale=C --locale-provider=icu --icu-locale=en-US-u-ka-shifted")
        .WithDatabase("ghayl_integration_tests")
        .WithUsername("postgres")
        .WithPassword("integration_test_pwd")
        .WithAutoRemove(true)
        .WithCleanUp(true)
        .Build();

    // RustFS (S3-compatible) replaces MinIO, whose images were withdrawn from Docker Hub and quay.io.
    private const int S3Port = 9000;
    private readonly IContainer _s3 = new ContainerBuilder("rustfs/rustfs:1.0.7")
        .WithPortBinding(S3Port, true)
        .WithEnvironment("RUSTFS_ACCESS_KEY", S3AccessKey)
        .WithEnvironment("RUSTFS_SECRET_KEY", S3SecretKey)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(S3Port).ForPath("/health")))
        .WithAutoRemove(true)
        .WithCleanUp(true)
        .Build();

    public async ValueTask InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _s3.StartAsync());
        await CreateS3BucketAsync();

        // Force host creation via the Server property (no leaked HttpClient)
        _ = Server;
        PrimaryJobStorage = Services.GetRequiredService<JobStorage>();
        PrimaryAuditingConfigurator = Services.GetServices<IHostedService>().OfType<AuditingConfigurator>().Single();

        // Migrate + seed the root tenant. The semaphore stops test classes sharing the DB
        // from migrating simultaneously.
        await _migrationLock.WaitAsync();
        try
        {
            await ProvisionRootTenantAsync();
        }
        finally
        {
            _migrationLock.Release();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        await _s3.DisposeAsync();
    }

    /// <summary>
    /// Removes tenants a test created from the shared tenant store. Use it for tenants that point at an
    /// unreachable database: later tests that walk every tenant (the legacy public-key migration job, for
    /// one) would otherwise count them as failures. Test order is not guaranteed, so clean up after yourself.
    /// </summary>
    public async Task RemoveTenantsAsync(IEnumerable<string> tenantIds)
    {
        ArgumentNullException.ThrowIfNull(tenantIds);
        using var scope = Services.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IMultiTenantStore<AppTenantInfo>>();
        foreach (var tenantId in tenantIds)
        {
            await store.RemoveAsync(tenantId);
        }
    }

    /// <summary>The S3 (RustFS) endpoint URL exposed to the host configuration; useful for tests that need to PUT bytes directly.</summary>
    public string S3ServiceUrl => $"http://{_s3.Hostname}:{_s3.GetMappedPublicPort(S3Port)}";

    private async Task CreateS3BucketAsync()
    {
        var config = new AmazonS3Config
        {
            ServiceURL = S3ServiceUrl,
            ForcePathStyle = true,
            UseHttp = true,
            AuthenticationRegion = "us-east-1"
        };

        using var client = new AmazonS3Client(
            new Amazon.Runtime.BasicAWSCredentials(S3AccessKey, S3SecretKey),
            config);

        try
        {
            await client.PutBucketAsync(new PutBucketRequest { BucketName = S3Bucket });
        }
        catch (AmazonS3Exception ex) when (ex.ErrorCode == "BucketAlreadyOwnedByYou" || ex.ErrorCode == "BucketAlreadyExists")
        {
            // Idempotent across factory re-creations.
        }
    }

    // Browsers always send an Origin header on the cross-origin auth POSTs (forgot-password, register,
    // self-register). Simulate that globally so front-end-origin resolution matches the allow-list above.
    protected override void ConfigureClient(HttpClient client)
    {
        ArgumentNullException.ThrowIfNull(client);
        client.DefaultRequestHeaders.Add("Origin", "http://localhost");
        base.ConfigureClient(client);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.UseEnvironment("Development");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DatabaseOptions:Provider"] = "POSTGRESQL",
                ["DatabaseOptions:ConnectionString"] = _postgres.GetConnectionString(),
                ["DatabaseOptions:MigrationsAssembly"] = "GhaylStack.Migrations.PostgreSQL",
                ["CachingOptions:Redis"] = "",
                ["JwtOptions:Issuer"] = TestConstants.JwtIssuer,
                ["JwtOptions:Audience"] = TestConstants.JwtAudience,
                ["JwtOptions:SigningKey"] = TestConstants.JwtSigningKey,
                ["JwtOptions:AccessTokenMinutes"] = "30",
                ["JwtOptions:RefreshTokenDays"] = "7",
                ["OriginOptions:OriginUrl"] = "http://localhost",
                ["CorsOptions:AllowedOrigins:0"] = "http://localhost",
                // Front-end origin resolution: allow the simulated browser Origin for self-service
                // flows, and set the same as the default so operator-driven flows (register/resend)
                // and the startup validation both resolve.
                ["FrontendOptions:AllowedOrigins:0"] = "http://localhost",
                ["FrontendOptions:DefaultOrigin"] = "http://localhost",
                ["OpenTelemetryOptions:Enabled"] = "false",
                ["EventingOptions:UseHostedServiceDispatcher"] = "false",
                ["Serilog:MinimumLevel:Default"] = "Warning",
                ["Serilog:MinimumLevel:Override:Microsoft.EntityFrameworkCore"] = "Fatal",
                ["Serilog:MinimumLevel:Override:Npgsql"] = "Fatal",
                ["Serilog:WriteTo:0:Name"] = "Console",
                ["Serilog:WriteTo:0:Args:restrictedToMinimumLevel"] = "Warning",
                ["Serilog:WriteTo:1:Name"] = "",
                ["MailOptions:UseSendGrid"] = "false",
                ["HangfireOptions:Username"] = "admin",
                ["HangfireOptions:Password"] = "integration-test-hangfire-pwd",
                ["HangfireOptions:Route"] = "/jobs",
                ["RateLimitingOptions:Enabled"] = "false",
                ["PasswordPolicy:EnforcePasswordExpiry"] = "false",
                ["Seed:DemoPassword"] = "Password123!",
                ["Seed:DefaultAdminPassword"] = TestConstants.DefaultPassword,
                ["SecurityHeadersOptions:Enabled"] = "false",
            });
            config.AddInMemoryCollection(StorageSettings());
        });

        builder.ConfigureServices(services =>
        {
            // Resolve download capabilities on the same dedicated TestServer as their issuing API.
            services.PostConfigure<GhaylStack.Modules.Files.Services.Delivery.ManagedFileDeliveryOptions>(delivery =>
            {
                delivery.Origin = "https://localhost";
                delivery.PathPrefix = S3Bucket;
            });

            // Only this in-process fixture can authorize the disposable database it just started.
            services.AddKeyedSingleton<Func<string?, bool>>("FreshInstallationDatabase",
                (string? value) => string.Equals(value, _postgres.GetConnectionString(), StringComparison.Ordinal));

            // Stamp the connection IP from a test header so forwarded-headers trust checks are testable.
            services.AddSingleton<IStartupFilter, TestRemoteIpStartupFilter>();
            services.AddSingleton<IStartupFilter, TestPermissionEndpointStartupFilter>();

            // The production TrustedProxyOptions read happens eagerly, before the test config overlay
            // applies (same quirk as storage below), so bind the trusted upstream here instead. Note what
            // that leaves these tests covering: overwriting the flags, the forward limit and both trust
            // lists wholesale replaces whatever the TrustedProxyOptions binding produced, so what runs
            // against TestConstants.TrustedProxyIp is the real middleware and the real placement of
            // UseForwardedHeaders, not the binding that feeds them in production. That binding is gated
            // separately, by Framework.Tests/Web/TrustedProxyOptionsBindingTests.
            services.PostConfigure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(forwarded =>
            {
                forwarded.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
                    | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
                forwarded.ForwardLimit = 1;
                forwarded.KnownProxies.Clear();
                forwarded.KnownIPNetworks.Clear();
                forwarded.KnownProxies.Add(System.Net.IPAddress.Parse(TestConstants.TrustedProxyIp));
            });

            // Remove hosted services that need unavailable infra or race migrations (RolePermissionSync,
            // Hangfire server + stale-lock cleanup, OutboxDispatcher); we register our own InMemory server below.
            var hostedServicesToRemove = services
                .Where(d => d.ServiceType == typeof(IHostedService) &&
                    (d.ImplementationType?.Name == "RolePermissionSyncHostedService" ||
                     d.ImplementationType?.FullName?.Contains("Hangfire", StringComparison.Ordinal) == true ||
                     d.ImplementationType?.Name == "HangfireStaleLockCleanupService" ||
                     d.ImplementationType?.Name == "OutboxDispatcherHostedService"))
                .ToList();
            foreach (var service in hostedServicesToRemove)
            {
                services.Remove(service);
            }

            services.AddHangfire(config => config.UseInMemoryStorage());
            services.AddHostedService<PrimaryHostStaticsRestorer>();
            services.AddHangfireServer(options =>
            {
                options.SchedulePollingInterval = TimeSpan.FromSeconds(1);
                options.Queues = ["default", "email"];
                options.WorkerCount = 2;
            });
            services.TryAddTransient<IJobService, HangfireService>();

            services.PostConfigure<JwtBearerOptions>(
                JwtBearerDefaults.AuthenticationScheme,
                options => options.RequireHttpsMetadata = false);

            // Replace real mail service with a no-op to avoid SMTP errors and Hangfire retries
            services.RemoveAll<IMailService>();
            services.AddSingleton<IMailService, NoOpMailService>();

            // Detailed errors in tests instead of generic "An unexpected error occurred"
            var existingHandlers = services.Where(d =>
                d.ServiceType == typeof(Microsoft.AspNetCore.Diagnostics.IExceptionHandler)).ToList();
            foreach (var h in existingHandlers) services.Remove(h);
            services.AddExceptionHandler<DetailedTestExceptionHandler>();

            // The API chooses a provider before the test overlay. Exercise the production S3 registrations.
            RewireStorageForS3(services);
            if (ScannerPort is { } port)
            {
                // Files also selects its scanner eagerly. Bind the scoped production
                // scanner to this host's container, independent of machine settings.
                var scanner = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Files:Scanner:Host"] = IPAddress.Loopback.ToString(),
                    ["Files:Scanner:Port"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["Files:Scanner:MaxBytes"] = "52428800",
                    ["Files:Scanner:TimeoutSeconds"] = "30",
                    ["Files:Scanner:MaxConcurrentScans"] = "4",
                }).Build();
                services.RemoveAll<IFileScanner>();
                services.Configure<HealthCheckServiceOptions>(options =>
                {
                    var previous = options.Registrations.SingleOrDefault(check => check.Name == "files-scanner");
                    if (previous is not null) options.Registrations.Remove(previous);
                });
                services.AddFileScanning(scanner, environment: null);
            }
        });
    }

    // This instance owns an empty RustFS container from its creation onward.
    private readonly DateTimeOffset _storageEpoch = DateTimeOffset.UtcNow;

    private Dictionary<string, string?> StorageSettings() => new()
    {
        ["Storage:Provider"] = "s3",
        ["Storage:S3:Bucket"] = S3Bucket,
        ["Storage:S3:ServiceUrl"] = S3ServiceUrl,
        ["Storage:S3:AccessKey"] = S3AccessKey,
        ["Storage:S3:SecretKey"] = S3SecretKey,
        ["Storage:S3:ForcePathStyle"] = "true",
        ["Storage:S3:PublicRead"] = "false",
        ["Storage:S3:Region"] = "us-east-1",
        ["Storage:S3:PublicBaseUrl"] = $"https://localhost/{S3Bucket}",
        ["Files:PublicDelivery:Origin"] = "https://localhost",
        ["Files:PublicDelivery:PathPrefix"] = S3Bucket,
        ["Files:UploadUrlTtlMinutes"] = "1",
        ["Files:UploadCleanup:CreateOnlyPendingUploads"] = "true",
        ["Files:UploadCleanup:ExclusiveHistoricalWriters"] = "true",
        ["Files:UploadCleanup:EnforcedSinceUtc"] = _storageEpoch.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        ["Files:UploadCleanup:MaximumGrantLifetime"] = "00:01:00",
        ["Files:UploadCleanup:MaximumRequestDuration"] = "00:00:10",
        ["Files:UploadCleanup:ClockSkewAllowance"] = "00:00:03",
    };

    private void RewireStorageForS3(IServiceCollection services)
    {
        services.RemoveAll<GhaylStack.Framework.Storage.Services.IStorageService>();
        services.RemoveAll<GhaylStack.Framework.Storage.Services.IUploadSnapshotStore>();
        services.RemoveAll<GhaylStack.Framework.Storage.Services.IUploadRetirementStore>();
        services.RemoveAll<GhaylStack.Framework.Storage.Local.LocalStorageService>();
        services.RemoveAll<GhaylStack.Framework.Storage.S3.S3StorageService>();
        services.RemoveAll<IAmazonS3>();
        var storage = new ConfigurationBuilder().AddInMemoryCollection(StorageSettings()).Build();
        GhaylStack.Framework.Storage.Extensions.AddGhaylStorage(services, storage);
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        // Disable ValidateOnBuild for .NET 10 minimal API dual-host model
        builder.UseServiceProviderFactory(new DefaultServiceProviderFactory(new ServiceProviderOptions
        {
            ValidateOnBuild = false,
            ValidateScopes = false
        }));

        return base.CreateHost(builder);
    }

    private async Task ProvisionRootTenantAsync()
    {
        // 1. Explicitly migrate the tenant catalog FIRST.
        using (var scope = Services.CreateScope())
        {
            var tenantDbContext = scope.ServiceProvider.GetRequiredService<TenantDbContext>();
            await tenantDbContext.Database.MigrateAsync();

            // 2. Seed Root Tenant if missing (ensures we don't wait for background service)
            var rootTenant = await tenantDbContext.TenantInfo.FindAsync(MultitenancyConstants.Root.Id);
            if (rootTenant is null)
            {
                rootTenant = new AppTenantInfo(
                    MultitenancyConstants.Root.Id,
                    MultitenancyConstants.Root.Name,
                    string.Empty,
                    MultitenancyConstants.Root.EmailAddress,
                    issuer: MultitenancyConstants.Root.Issuer);

                var validUpto = DateTime.UtcNow.AddYears(1);
                rootTenant.SetValidity(validUpto);
                await tenantDbContext.TenantInfo.AddAsync(rootTenant);
                await tenantDbContext.SaveChangesAsync();
            }

            // 3. Run all module migrations (identity, audit, webhook schemas)
            var setter = scope.ServiceProvider.GetRequiredService<IMultiTenantContextSetter>();
            setter.MultiTenantContext = new MultiTenantContext<AppTenantInfo>(rootTenant);

            foreach (var init in scope.ServiceProvider.GetServices<IDbInitializer>())
            {
                await init.MigrateAsync(CancellationToken.None);
            }

            // 4. Seed all modules (admin user, roles, permissions, groups)
            foreach (var init in scope.ServiceProvider.GetServices<IDbInitializer>())
            {
                await init.SeedAsync(CancellationToken.None);
            }

            // 5. Run the role-permission syncer through the production code path.
            var syncer = scope.ServiceProvider.GetRequiredService<GhaylStack.Modules.Identity.Authorization.RolePermissionSyncer>();
            await syncer.SyncAsync(CancellationToken.None);
        }
    }
}
