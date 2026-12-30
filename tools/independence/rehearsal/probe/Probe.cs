using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using GhaylStack.Framework.Caching;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Services;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Webhooks.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using StackExchange.Redis;

// Called only inside run.py's disposable network namespace. Never accept an endpoint.
if (!File.Exists("/.dockerenv") || NetworkInterface.GetAllNetworkInterfaces()
    .Any(n => n.NetworkInterfaceType != NetworkInterfaceType.Loopback))
    return 2;

try
{
    await Probe.RunAsync(args.Single());
    return 0;
}
catch (Exception error)
{
    // Only the exception type may leave the container on failure. The message
    // and inner exceptions can include SQL, connection details and object keys.
    Console.Error.WriteLine(error.GetType().Name);
    return 1;
}

internal static class Probe
{
    private const string Bucket = "rehearsal-files";
    private const string Ring = "rehearsal:DataProtection-Keys";
    private static readonly string[] Tenants = ["acme", "globex", "root"];

    private sealed record Asset(string Key, string Type, byte[] Bytes);
    private sealed record Backup(byte[][] Ring, List<Asset> Assets);
    private sealed record Actor(string Tenant, string Id, string Name);

    private static string Value(string name) =>
        Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException();

    private static void Require(bool condition, string check)
    {
        if (!condition) throw new InvalidDataException(check);
    }

    public static async Task RunAsync(string action)
    {
        var settings = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["CachingOptions:Redis"] = "127.0.0.1:6379",
            ["CachingOptions:KeyPrefix"] = "rehearsal"
        }).Build();

        // Use this revision's product registration and purpose, including the application
        // discriminator. A changed ring key or purpose must fail the cross-build read.
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(settings);
        services.AddLogging();
#if PREVIOUS_INSTALLATION
        services.AddHeroCaching(settings);
#else
        services.AddGhaylCaching(settings);
#endif
        using var provider = services.BuildServiceProvider();
        using var redis = provider.GetRequiredService<IConnectionMultiplexer>();
        var cache = redis.GetDatabase();
        using var s3 = new AmazonS3Client(
            new BasicAWSCredentials(Value("RUSTFS_ACCESS_KEY"), Value("RUSTFS_SECRET_KEY")),
            new AmazonS3Config
            {
                ServiceURL = "http://127.0.0.1:9000", ForcePathStyle = true, UseHttp = true,
                AuthenticationRegion = "us-east-1"
            });

        if (action == "restore")
        {
            Require(!await cache.KeyExistsAsync(Ring), "empty destination ring");
            var copy = await JsonSerializer.DeserializeAsync<Backup>(Console.OpenStandardInput())
                ?? throw new InvalidDataException();
            Require(copy.Ring.Length > 0 && copy.Assets.Count == Tenants.Length, "backup inventory");
            await s3.PutBucketAsync(new PutBucketRequest { BucketName = Bucket });
            foreach (var asset in copy.Assets) await PutAsync(s3, asset);
            foreach (var key in copy.Ring) await cache.ListRightPushAsync(Ring, key);
            return;
        }

        await using var db = new NpgsqlConnection(new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1", Port = 5432, Username = "postgres", Database = "gs_snapshot_rehearsal",
            Password = Value("POSTGRES_PASSWORD"), Pooling = false, CommandTimeout = 20
        }.ConnectionString);
        await db.OpenAsync();
#if !PREVIOUS_INSTALLATION
        if (action == "inspect")
        {
            // Return a fixed enumeration only. No driver exception text or connection values.
            var result = "complete";
            try
            {
                await GhaylStack.PostgresSchema.PostgresInspection.VerifyAsync(
                    db, false, false, true, CancellationToken.None);
            }
            catch (InvalidOperationException refusal)
            {
                var reasons = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["PostgreSQL inspection requires"] = "session",
                    ["PostgreSQL migration history"] = "history",
                    ["PostgreSQL physical verification"] = "physical",
                    ["PostgreSQL inspection exceeded"] = "timing",
                    ["PostgreSQL migrations are pending"] = "pending"
                };
                result = reasons.FirstOrDefault(pair =>
                    refusal.Message.StartsWith(pair.Key, StringComparison.Ordinal)).Value ?? "other";
            }
            Console.WriteLine(result);
            return;
        }
#endif
        var actors = await CheckAccountsAsync(db);
        var protector = new WebhookSecretProtector(provider.GetRequiredService<IDataProtectionProvider>());
        if (action == "seed")
        {
            await s3.PutBucketAsync(new PutBucketRequest { BucketName = Bucket });
            foreach (var actor in actors) await SeedAsync(db, s3, protector, actor);
            return;
        }

        Require(action == "verify", "probe verb");
        var keys = await cache.ListRangeAsync(Ring);
        Require(keys.Length > 0, "populated key ring");
        var files = new List<Asset>();
        foreach (var actor in actors)
            files.Add(await VerifyAsync(db, s3, protector, actor));

        var listed = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = Bucket });
        Require(listed.IsTruncated != true && listed.S3Objects is { } objects &&
            objects.Select(o => o.Key).Order(StringComparer.Ordinal)
                .SequenceEqual(files.Select(f => f.Key).Order(StringComparer.Ordinal)), "object inventory");

        // Private pipe to the parent process only. It keeps this backup in memory.
        var copyOut = new Backup(keys.Select(k => (byte[]?)k ?? throw new InvalidDataException()).ToArray(), files);
        await JsonSerializer.SerializeAsync(Console.OpenStandardOutput(), copyOut);
    }

    private static async Task<List<Actor>> CheckAccountsAsync(NpgsqlConnection db)
    {
        await using var query = new NpgsqlCommand("""
            SELECT t."Id", u."Id", u."UserName", u."PasswordHash"
            FROM tenant."Tenants" t
            JOIN identity."Users" u ON u."TenantId" = t."Id" AND u."Email" = t."AdminEmail"
            JOIN identity."UserRoles" ur ON ur."TenantId" = t."Id" AND ur."UserId" = u."Id"
            JOIN identity."Roles" r ON r."TenantId" = t."Id" AND r."Id" = ur."RoleId"
            WHERE lower(r."Name") = 'admin' AND u."IsActive" AND t."ConnectionString" = ''
            ORDER BY t."Id" COLLATE "C"
            """, db);
        var actors = new List<Actor>();
        var hasher = new PasswordHasher<GhaylUser>();
        await using var reader = await query.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var actor = new Actor(reader.GetString(0), reader.GetString(1), reader.GetString(2));
            var user = new GhaylUser { Id = actor.Id, UserName = actor.Name };
            var hash = reader.GetString(3);
            var password = Value("Seed__DemoPassword");
            Require(hasher.VerifyHashedPassword(user, hash, password) != PasswordVerificationResult.Failed &&
                hasher.VerifyHashedPassword(user, hash, password + "x") == PasswordVerificationResult.Failed,
                "password verification");
            actors.Add(actor);
        }
        Require(actors.Select(a => a.Tenant).SequenceEqual(Tenants), "tenant admin coverage");
        return actors;
    }

    private static async Task PutAsync(IAmazonS3 s3, Asset asset)
    {
        using var content = new MemoryStream(asset.Bytes);
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = Bucket, Key = asset.Key, InputStream = content, ContentType = asset.Type
        });
    }

    private static string Challenge(Actor actor) => Value("WITNESS") + actor.Tenant;
    private static byte[] Payload(Actor actor) =>
        Encoding.UTF8.GetBytes($"ملف خاص\0{actor.Tenant}\r\n{actor.Id}");

    private static async Task SeedAsync(NpgsqlConnection db, IAmazonS3 s3, WebhookSecretProtector protector, Actor actor)
    {
        var id = Guid.NewGuid();
        var key = StorageKeyBuilder.Build(actor.Tenant, "Rehearsal", id, "proof.bin",
            DateTimeOffset.UtcNow, Visibility.Private);
        var asset = new Asset(key, "application/octet-stream", Payload(actor));
        await PutAsync(s3, asset);
        // This synthetic fixture has no running API, workers or delivery endpoints.
        // Use the existing owner and shadow tenant columns as a linked backup witness.
        await using var query = new NpgsqlCommand("""
            WITH asset AS (
                INSERT INTO files."FileAssets"
                  ("Id","TenantId","OwnerType","FileName","OriginalFileName","ContentType","SizeBytes",
                   "StorageKey","Visibility","Status","ScanStatus","CreatedByUserId","CreatedAtUtc","IsDeleted")
                VALUES ($1,$2,'Rehearsal','proof.bin','ملف.bin',$3,$4,$5,1,1,1,$6,now(),false)
            ), hook AS (
                INSERT INTO webhooks."Subscriptions"
                  ("Id","TenantId","Url","EventsCsv","ProtectedSecret","IsActive","CreatedAtUtc")
                VALUES ($7,$2,'https://example.invalid/disabled','Rehearsal',$8,false,now())
            )
            INSERT INTO audit."AuditRecords"
              ("Id","TenantId","UserId","UserName","OccurredAtUtc","ReceivedAtUtc","Source",
               "EventType","Severity","Tags","PayloadJson","CorrelationId")
            VALUES ($9,$2,$6,$10,'2026-01-01T00:30:00+04:00',now(),'Rehearsal',1,1,0,'{}',$11)
            """, db);
        foreach (var value in new object[]
        {
            id, actor.Tenant, asset.Type, asset.Bytes.LongLength, key, actor.Id, Guid.NewGuid(),
            protector.Protect(Challenge(actor)) ?? throw new InvalidDataException(),
            Guid.NewGuid(), actor.Name, id.ToString()
        })
            query.Parameters.Add(new NpgsqlParameter { Value = value });
        Require(await query.ExecuteNonQueryAsync() == 1, "fixture write");
    }

    private static async Task<Asset> VerifyAsync(NpgsqlConnection db, IAmazonS3 s3, WebhookSecretProtector protector, Actor actor)
    {
        await using var query = new NpgsqlCommand("""
            SELECT f."StorageKey", f."ContentType", f."SizeBytes", w."ProtectedSecret"
            FROM files."FileAssets" f
            JOIN audit."AuditRecords" a ON a."TenantId" = f."TenantId"
              AND a."CorrelationId" = f."Id"::text AND a."UserId" = f."CreatedByUserId"
            JOIN webhooks."Subscriptions" w ON w."TenantId" = f."TenantId"
            WHERE f."TenantId" = $1 AND a."UserId" = $2 AND a."UserName" = $3
              AND a."Source" = 'Rehearsal' AND a."OccurredAtUtc" = '2025-12-31T20:30:00Z'
              AND w."EventsCsv" = 'Rehearsal' AND NOT w."IsActive"
              AND f."Visibility" = 1 AND f."Status" = 1 AND NOT f."IsDeleted"
            """, db);
        foreach (var value in new[] { actor.Tenant, actor.Id, actor.Name })
            query.Parameters.Add(new NpgsqlParameter { Value = value });
        await using var reader = await query.ExecuteReaderAsync();
        Require(await reader.ReadAsync(), "file, audit and subscription links");
        string key = reader.GetString(0), type = reader.GetString(1);
        var size = reader.GetInt64(2);
        var secret = reader.GetString(3);
        Require(!await reader.ReadAsync(), "unique witness");
        Require(key.StartsWith($"private/tenants/{actor.Tenant}/", StringComparison.Ordinal) &&
                StorageKeyBuilder.IsUnderVisibilityRoot(key, Visibility.Private), "tenant storage key");
        Require(secret != Challenge(actor) && protector.Unprotect(secret) == Challenge(actor), "webhook recovery");
        using var response = await s3.GetObjectAsync(Bucket, key);
        using var buffer = new MemoryStream();
        await response.ResponseStream.CopyToAsync(buffer);
        var bytes = buffer.ToArray();
        Require(bytes.LongLength == size && bytes.SequenceEqual(Payload(actor)) &&
                response.Headers.ContentType == type, "stored object");
        return new Asset(key, type, bytes);
    }
}
