using System.ComponentModel;
using System.Diagnostics;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

const string maintenance = "../../../deploy/docker/maintenance";
const string migratorProject = "../GhaylStack.DbMigrator/GhaylStack.DbMigrator.csproj";
const string bucket = "ghaylstack-uploads";
const string region = "us-east-1";

var builder = DistributedApplication.CreateBuilder(args);
var settings = builder.Configuration;
var local = builder.ExecutionContext.IsRunMode;
var development = local && builder.Environment.IsDevelopment();
var prefix = ResourcePrefix(settings["LocalResources:Prefix"], builder.Environment.ApplicationName);
var lifetime = settings["LocalResources:Lifetime"] == "Session"
    ? ContainerLifetime.Session
    : ContainerLifetime.Persistent;

var postgresVolume = $"{prefix}-postgres18-alpine-data";
var cacheVolume = $"{prefix}-redis-data";
var storageVolume = $"{prefix}-rustfs-data";

var https = string.Equals(settings["GHAYL_WEB_HTTPS"], "true", StringComparison.OrdinalIgnoreCase);
var scheme = https ? "https" : "http";
var adminOrigin = $"{scheme}://localhost:5173";
var dashboardOrigin = $"{scheme}://localhost:5174";

var postgres = builder.AddPostgres("postgres")
    .WithDockerfile("../../../deploy/docker/postgres")
    .WithLifetime(lifetime)
    .WithDataVolume(postgresVolume)
    .WithEnvironment("POSTGRES_INITDB_ARGS",
        "--encoding=UTF8 --locale=C --locale-provider=icu --icu-locale=en-US-u-ka-shifted");
var database = postgres.AddDatabase("ghaylstack-db");

var cache = builder.AddContainer("redis", "valkey/valkey", "9.2.1-alpine")
    .WithDockerfile(maintenance, stage: "valkey-alpine")
    .WithLifetime(lifetime)
    .WithVolume(cacheVolume, "/data")
    .WithEndpoint(targetPort: 6379, scheme: "tcp", name: "tcp");

var storageUser = DevelopmentSecret("rustfs-user", "Parameters:rustfs-user", accessKey: true);
var storagePassword = DevelopmentSecret("rustfs-password", "Parameters:rustfs-password");
var storage = builder.AddContainer("rustfs", "rustfs/rustfs", "1.0.7")
    .WithDockerfile(maintenance, stage: "rustfs")
    .WithLifetime(lifetime)
    .WithVolume(storageVolume, "/data")
    .WithHttpEndpoint(targetPort: 9000, name: "api")
    .WithHttpEndpoint(targetPort: 9001, name: "console")
    .WithEnvironment("RUSTFS_ACCESS_KEY", storageUser)
    .WithEnvironment("RUSTFS_SECRET_KEY", storagePassword)
    .WithEnvironment("RUSTFS_CONSOLE_ENABLE", "true")
    .WithEnvironment("RUSTFS_CORS_ALLOWED_ORIGINS", string.Join(',', adminOrigin, dashboardOrigin));

var initialize = builder.AddContainer("rustfs-init", "amazon/aws-cli", "2.43.2")
    .WithDockerfile(maintenance, stage: "aws-cli")
    .WithEntrypoint("/bin/sh")
    .WithArgs("/aws/private-origin.sh")
    .WithEnvironment("AWS_ACCESS_KEY_ID", storageUser)
    .WithEnvironment("AWS_SECRET_ACCESS_KEY", storagePassword)
    .WithEnvironment("AWS_DEFAULT_REGION", region)
    .WaitFor(storage);

var adminPassword = DevelopmentSecret("admin-password", "Seed:DefaultAdminPassword");
var migrate = DatabaseClient("db-migrator", migratorProject)
    .WithEnvironment("DatabaseOptions__ConnectionString", database.Resource.ConnectionStringExpression)
    .WithEnvironment("Seed__DefaultAdminPassword", adminPassword)
    .WithArgs("apply", "--seed");

var api = DatabaseClient("api", "../GhaylStack.Api/GhaylStack.Api.csproj")
    .WithEnvironment("DatabaseOptions__ConnectionString", $"{database.Resource.ConnectionStringExpression};Minimum Pool Size=5")
    .WithEnvironment("CachingOptions__Redis", cache.GetEndpoint("tcp").Property(EndpointProperty.HostAndPort))
    .WithEnvironment("CachingOptions__EnableSsl", "false")
    .WithEnvironment("FrontendOptions__AllowedOrigins__0", adminOrigin)
    .WithEnvironment("FrontendOptions__AllowedOrigins__1", dashboardOrigin)
    .WithEnvironment("FrontendOptions__DefaultOrigin", dashboardOrigin)
    .WithExternalHttpEndpoints()
    .WaitFor(cache)
    .WaitForCompletion(initialize)
    .WaitForCompletion(migrate);

const string dashboardPassword = "HangfireOptions:Password";
if (settings[dashboardPassword] is { Length: < 12 })
{
    throw new InvalidOperationException("HangfireOptions:Password requires at least 12 characters.");
}

var jobsUser = DevelopmentSecret("hangfire-user", "HangfireOptions:UserName", accessKey: true);
var jobsPassword = DevelopmentSecret("hangfire-password", dashboardPassword);
var publicApi = api.GetEndpoint("https");
api.WithEnvironment("HangfireOptions__UserName", jobsUser)
    .WithEnvironment("HangfireOptions__Password", jobsPassword)
    .WithEnvironment("Storage__Provider", "s3")
    .WithEnvironment("Storage__S3__Bucket", bucket)
    .WithEnvironment("Storage__S3__Region", region)
    .WithEnvironment("Storage__S3__ServiceUrl", storage.GetEndpoint("api"))
    .WithEnvironment("Storage__S3__AccessKey", storageUser)
    .WithEnvironment("Storage__S3__SecretKey", storagePassword)
    .WithEnvironment("Storage__S3__ForcePathStyle", "true")
    .WithEnvironment("Storage__S3__PublicRead", "false")
    .WithEnvironment("Storage__S3__PublicBaseUrl", $"{publicApi}/{bucket}")
    .WithEnvironment("Files__PublicDelivery__Origin", publicApi)
    .WithEnvironment("Files__PublicDelivery__PathPrefix", bucket);

IResourceBuilder<ParameterResource>? demoPassword = null;
if (development)
{
    demoPassword = DevelopmentSecret("demo-password", "Seed:DemoPassword");
    var demo = DatabaseClient("demo-seeder", migratorProject)
        .WithEnvironment("DatabaseOptions__ConnectionString", database.Resource.ConnectionStringExpression)
        .WithEnvironment("DOTNET_ENVIRONMENT", Environments.Development)
        .WithEnvironment("Seed__DemoPassword", demoPassword)
        .WithArgs("seed-demo")
        .WaitForCompletion(migrate);
    api.WaitForCompletion(demo);

    var mail = builder.AddContainer("mailpit", "axllent/mailpit", "v1.34.1")
        .WithEndpoint(targetPort: 1025, name: "smtp", scheme: "tcp")
        .WithHttpEndpoint(targetPort: 8025, name: "inbox");
    var smtp = mail.GetEndpoint("smtp");
    api.WaitFor(mail)
        .WithEnvironment("MailOptions__UseSendGrid", "false")
        .WithEnvironment("MailOptions__From", "noreply@ghaylstack.local")
        .WithEnvironment("MailOptions__Smtp__Host", smtp.Property(EndpointProperty.Host))
        .WithEnvironment("MailOptions__Smtp__Port", smtp.Property(EndpointProperty.Port));

    if (settings.GetValue<bool>("DevelopmentTools:PgAdmin"))
    {
        postgres.WithPgAdmin(tool => tool
            .WithImageTag("9.20.0")
            .WithDockerfile(maintenance, stage: "pgadmin")
            .WithHostPort(5050));
    }

    if (settings.GetValue<bool>("DevelopmentTools:RedisInsight"))
    {
        builder.AddContainer("redis-insight", "redis/redisinsight", "3.10.2")
            .WithDockerfile(maintenance, stage: "redis-insight")
            .WithHttpEndpoint(port: 5540, targetPort: 5540)
            .WithEnvironment("RI_REDIS_HOST0", "redis")
            .WithEnvironment("RI_REDIS_PORT0", "6379")
            .WithEnvironment("RI_REDIS_ALIAS0", "ghaylstack-cache")
            .WithEnvironment("RI_ACCEPT_TERMS_AND_CONDITIONS", "true")
            .WaitFor(cache);
    }
}

//#if (frontend)
var certificatePassword = string.IsNullOrEmpty(settings["GHAYL_WEB_PFX_PASSWORD"])
    ? null
    : builder.AddParameterFromConfiguration("web-pfx-password", "GHAYL_WEB_PFX_PASSWORD", secret: true);
AddClient("admin", 5173);
AddClient("dashboard", 5174);

void AddClient(string client, int port)
{
    var web = builder.AddJavaScriptApp($"{prefix}-{client}", $"../../../clients/{client}", "dev")
        .WithNpm()
        .WithReference(api)
        .WaitFor(api)
        .WithEnvironment("VITE_API_BASE_URL", publicApi)
        .WithEnvironment("GHAYL_WEB_HTTPS", https ? "true" : "false")
        .WithEnvironment("GHAYL_WEB_PFX_PATH", settings["GHAYL_WEB_PFX_PATH"] ?? string.Empty)
        .WithEndpoint(port: port, targetPort: port, scheme: scheme, name: scheme, isProxied: false)
        .WithExternalHttpEndpoints();

    // Only the local dev server can consume the same fixture parameter as the seeder.
    if (demoPassword is not null)
    {
        web.WithEnvironment("GHAYL_LOCAL_DEMO_PASSWORD", demoPassword);
    }

    if (certificatePassword is null)
    {
        web.WithEnvironment("GHAYL_WEB_PFX_PASSWORD", string.Empty);
    }
    else
    {
        web.WithEnvironment("GHAYL_WEB_PFX_PASSWORD", certificatePassword);
    }
}
//#else
// The API still advertises both client origins when the template omits the clients.
//#endif

if (local)
{
    var runtime = Environment.GetEnvironmentVariable("ASPIRE_CONTAINER_RUNTIME");
    if (string.IsNullOrWhiteSpace(runtime))
    {
        runtime = "docker";
    }

    PrepareVolume(runtime, postgresVolume);
    PrepareVolume(runtime, cacheVolume);
    PrepareVolume(runtime, storageVolume);
}

await builder.Build().RunAsync().ConfigureAwait(false);

IResourceBuilder<ParameterResource> DevelopmentSecret(string name, string key, bool accessKey = false)
{
    // Explicit configuration always wins. Never invent credentials for a deployed resource.
    if (!development || settings[key] is not null)
    {
        return builder.AddParameterFromConfiguration(name, key, secret: true);
    }

    var policy = new GenerateParameterDefault
    {
        MinLength = accessKey ? 20 : 32,
        Lower = true,
        Upper = true,
        Numeric = true,
        Special = !accessKey,
        MinLower = 2,
        MinUpper = 2,
        MinNumeric = 2,
        MinSpecial = accessKey ? 0 : 2
    };

    // The local seed and the UI must keep the same value across restarts.
    return builder.AddParameter(name, policy, secret: true, persist: true);
}

IResourceBuilder<DotnetProjectResource> DatabaseClient(string name, string path) =>
    builder.AddDotnetProject($"{prefix}-{name}", path)
        .WithReference(database)
        .WithEnvironment("DatabaseOptions__Provider", "POSTGRESQL")
        .WithEnvironment("DatabaseOptions__MigrationsAssembly", "GhaylStack.Migrations.PostgreSQL")
        .WaitFor(database);

static string ResourcePrefix(string? requested, string application)
{
    const string suffix = ".AppHost";
    var name = string.IsNullOrWhiteSpace(requested) ? application : requested;
    if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
    {
        name = name[..^suffix.Length];
    }

    var prefix = name.Replace('.', '-');
    if (prefix.Length == 0 || !char.IsAsciiLetter(prefix[0]) || prefix[^1] == '-'
        || prefix.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-'))
    {
        throw new InvalidOperationException("LocalResources:Prefix must form a valid resource name.");
    }

    return string.Concat(prefix.Select(char.ToLowerInvariant));
}

static void PrepareVolume(string runtime, string name)
{
    // A named volume can already hold data from a previous run. Creation is idempotent.
    var start = new ProcessStartInfo(runtime)
    {
        ArgumentList = { "volume", "create", name },
        UseShellExecute = false,
        CreateNoWindow = true
    };

    try
    {
        using var process = Process.Start(start);
        if (process is not null)
        {
            if (!process.WaitForExit(15_000))
            {
                process.Kill(entireProcessTree: true);
            }
            else if (process.ExitCode == 0)
            {
                return;
            }
        }
    }
    catch (Exception error) when (error is Win32Exception or InvalidOperationException)
    {
        // Report a bounded preflight failure below. Aspire owns container startup.
    }

    Console.Error.WriteLine($"Could not pre-create volume '{name}'. Verify the local container runtime.");
}
