using Amazon.S3;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Local;
using GhaylStack.Framework.Storage.S3;
using GhaylStack.Framework.Storage.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
#if GHAYL_SEALED_FIXTURE
using System.Globalization;
using System.Net.NetworkInformation;
using Amazon.Runtime;
using Amazon.S3.Model;
using Npgsql;
#endif

namespace GhaylStack.Tests.Fresh;

/// <summary>Test-only ownership check shared by both disposable hosts.</summary>
internal static class FreshStorage
{
    private const string SigningClient = "Ghayl.Storage.S3.Presign";

    internal static void RequireLoopback(string location)
    {
#if GHAYL_SEALED_FIXTURE
        if (!string.Equals(location, SealedFixture.StorageOrigin, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The sealed fixture requires its private object store.");
        }
#endif
        if (!Uri.TryCreate(location, UriKind.Absolute, out var address) ||
            address.Scheme != Uri.UriSchemeHttp || !address.IsLoopback ||
            address.Port <= 0 || address.IsDefaultPort || address.AbsolutePath != "/" ||
            address.UserInfo.Length != 0 || address.Query.Length != 0 || address.Fragment.Length != 0)
        {
            throw new InvalidOperationException("Fresh tests require a loopback object store with a mapped port.");
        }
    }

    internal static void Bind(IServiceCollection services, string connection, string location,
        string bucket, string access, string secret)
    {
        RequireLoopback(location);
        if (string.IsNullOrWhiteSpace(connection) || string.IsNullOrWhiteSpace(bucket) ||
            string.IsNullOrEmpty(access) || string.IsNullOrEmpty(secret))
        {
            throw new InvalidOperationException("The fresh fixture is missing a required resource.");
        }

        // Replace the selection made before the test configuration overlay.
        services.RemoveAll<IStorageService>();
        services.RemoveAll<IUploadSnapshotStore>();
        services.RemoveAll<IUploadRetirementStore>();
        services.RemoveAll<LocalStorageService>();
        services.RemoveAll<S3StorageService>();
        services.RemoveAll<IAmazonS3>();
        services.RemoveAllKeyed<IAmazonS3>(SigningClient);
        services.RemoveAll<IConfigureOptions<S3StorageOptions>>();
        services.RemoveAll<IPostConfigureOptions<S3StorageOptions>>();
        var local = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Storage:Provider"] = "s3",
            ["Storage:S3:Bucket"] = bucket,
            ["Storage:S3:ServiceUrl"] = location,
            ["Storage:S3:PresignServiceUrl"] = location,
            ["Storage:S3:AccessKey"] = access,
            ["Storage:S3:SecretKey"] = secret,
            ["Storage:S3:ForcePathStyle"] = "true",
            ["Storage:S3:PublicRead"] = "false",
            ["Storage:S3:Region"] = "us-east-1",
            ["Storage:S3:PublicBaseUrl"] = $"https://localhost/{bucket}"
        }).Build();
        services.AddGhaylStorage(local);

        // The host checks this registration before the tenant pipeline starts.
        services.AddKeyedSingleton<Func<string?, bool>>("FreshInstallationDatabase",
            (root, _) => candidate => string.Equals(connection, candidate, StringComparison.Ordinal)
                && OwnsStorage(root, location, bucket, access, secret));
    }

    private static bool OwnsStorage(IServiceProvider root, string location, string bucket, string access, string secret)
    {
        var settings = root.GetRequiredService<IOptions<S3StorageOptions>>().Value;
        if (settings.ServiceUrl != location || settings.PresignServiceUrl != location ||
            settings.Bucket != bucket || settings.AccessKey != access || settings.SecretKey != secret ||
            !settings.ForcePathStyle || settings.PublicRead || !string.IsNullOrEmpty(settings.Prefix))
        {
            return false;
        }

        using var scope = root.CreateScope();
        var provider = scope.ServiceProvider;
        var requests = provider.GetRequiredService<IAmazonS3>();
        var grants = provider.GetRequiredKeyedService<IAmazonS3>(SigningClient);
        if (!PointsTo(requests, location) || !PointsTo(grants, location))
        {
            return false;
        }

        var snapshot = provider.GetRequiredService<IUploadSnapshotStore>();
        var retirement = provider.GetRequiredService<IUploadRetirementStore>();
        if (!ReferenceEquals(snapshot, retirement) || snapshot.GetType().Assembly != typeof(S3StorageService).Assembly ||
            snapshot.GetType().FullName != "GhaylStack.Framework.Storage.S3.S3UploadSnapshotStore")
        {
            return false;
        }

        var storage = provider.GetRequiredService<IStorageService>();
        // The purge experiment registers a scoped quota wrapper around the fixture's S3 service.
        return storage is S3StorageService ||
            (storage is QuotaMeteredStorageService &&
                ReferenceEquals(storage, provider.GetService<QuotaMeteredStorageService>()));
    }

    private static bool PointsTo(IAmazonS3 client, string location) =>
        client.Config is AmazonS3Config { ForcePathStyle: true } config &&
        string.Equals(config.ServiceURL?.TrimEnd('/'), location, StringComparison.Ordinal);
}
#if GHAYL_SEALED_FIXTURE

// One test process, two new stores. The runner owns image, namespace, mount and teardown checks.
// A loopback address alone does not prove that the runner supplied disposable resources.
internal sealed class SealedFixture(string bucket)
{
    internal const string StorageOrigin = "http://127.0.0.1:9000";
    private const string DatabaseUser = "postgres";
    private const string Refusal = "The sealed fixture could not verify its private resources.";
    private static int _started;
    private string? _verifiedConnection;

    internal Uri Endpoint { get; } = new(StorageOrigin);
    internal static string AccessKey { get; } = ReadToken("GHAYL_SEALED_S3_ACCESS");
    internal static string SecretKey { get; } = ReadToken("GHAYL_SEALED_S3_SECRET");

    internal string GetConnectionString() => _verifiedConnection ?? throw new InvalidOperationException(Refusal);

    internal async Task PrepareAsync()
    {
        Require(Interlocked.Exchange(ref _started, 1) == 0);
        RequirePrivateProcess();
        FreshStorage.RequireLoopback(Endpoint.OriginalString);
        Require(bucket is "ghayl-integration-test-uploads" or "ghayl-middleware-test-uploads");

        var run = ReadToken("GHAYL_SEALED_RUN");
        var password = ReadToken("GHAYL_SEALED_DB_PASSWORD");
        Require(new HashSet<string>(StringComparer.Ordinal) { run, password, AccessKey, SecretKey }.Count == 4);
        var database = "ghayl_" + run;
        var target = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = 5432,
            Database = database,
            Username = DatabaseUser,
            Password = password,
            RequireAuth = "ScramSHA256", // Npgsql expects a provider mode name here.
            GssEncryptionMode = GssEncryptionMode.Disable,
            SslMode = SslMode.Disable,
            Timeout = 5,
        };

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var token = deadline.Token;
        var probe = new NpgsqlConnectionStringBuilder(target.ConnectionString)
        {
            Pooling = false,
            Enlist = false,
            CommandTimeout = 5,
            Options = "-c default_transaction_read_only=on -c search_path=pg_catalog",
        };
        await using var connection = new NpgsqlConnection(probe.ConnectionString);
        await connection.OpenAsync(token);
        await RequireEmptyDatabaseAsync(connection, database, token);
        await CreatePrivateBucketAsync(token);
        await RequireEmptyDatabaseAsync(connection, database, token);
        RequirePrivateProcess();
        _verifiedConnection = target.ConnectionString;
    }

    private static void Require(bool accepted)
    {
        if (!accepted)
        {
            throw new InvalidOperationException(Refusal);
        }
    }

    private static string ReadToken(string key)
    {
        var value = Environment.GetEnvironmentVariable(key);
        if (value is not { Length: 32 } || !value.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f'))
        {
            throw new InvalidOperationException(Refusal);
        }
        return value;
    }

    private static void RequirePrivateProcess()
    {
        Require(OperatingSystem.IsLinux());
        var status = File.ReadAllLines("/proc/self/status");
        string[] Fields(string prefix) => status.Single(line => line.StartsWith(prefix, StringComparison.Ordinal))
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[1..];
        var users = Fields("Uid:");
        Require(users.Length == 4 && users.All(value => value == users[0]) &&
            uint.TryParse(users[0], NumberStyles.None, CultureInfo.InvariantCulture, out var uid) && uid != 0);
        Require(Fields("NoNewPrivs:") is ["1"]);
        foreach (var prefix in new[] { "CapInh:", "CapPrm:", "CapEff:", "CapBnd:", "CapAmb:" })
        {
            Require(Fields(prefix) is ["0000000000000000"]);
        }

        var network = NetworkInterface.GetAllNetworkInterfaces().Single();
        Require(network.Name == "lo" && network.NetworkInterfaceType == NetworkInterfaceType.Loopback);
        var addresses = network.GetIPProperties().UnicastAddresses.Select(item => item.Address).ToArray();
        Require(addresses.Contains(IPAddress.Loopback) && addresses.All(address =>
            address.Equals(IPAddress.Loopback) || address.Equals(IPAddress.IPv6Loopback)));
        foreach (var socket in new[] { "/run/docker.sock", "/var/run/docker.sock", "/run/containerd/containerd.sock",
                     "/run/podman/podman.sock", $"/run/user/{users[0]}/docker.sock" })
        {
            Require(!Path.Exists(socket));
        }

        // Check names only. No inherited connection, credential provider or proxy configuration.
        string[] forbidden = ["HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY", "AWS_", "PG", "DOCKER", "TESTCONTAINERS",
            "RUSTFS", "Storage__", "DatabaseOptions__", "ConnectionStrings__", "GN_TEST_POSTGRES_IMAGE"];
        foreach (string name in Environment.GetEnvironmentVariables().Keys)
        {
            if (name == "AWS_EC2_METADATA_DISABLED")
            {
                Require(Environment.GetEnvironmentVariable(name) == "true");
                continue;
            }
            Require(!forbidden.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
        }
    }

    private static async Task RequireEmptyDatabaseAsync(NpgsqlConnection connection, string database, CancellationToken token)
    {
        const string sql = """
            SELECT current_database() = $1::name
                AND current_user = 'postgres' AND session_user = 'postgres'
                AND inet_server_addr() = '127.0.0.1'::inet AND inet_server_port() = 5432
                AND inet_client_addr() = '127.0.0.1'::inet
                AND current_setting('server_version_num') = '180007'
                AND current_setting('transaction_read_only') = 'on'
                AND EXISTS (SELECT FROM pg_database WHERE datname = current_database()
                    AND datdba = 'postgres'::regrole AND NOT datistemplate
                    AND pg_encoding_to_char(encoding) = 'UTF8'
                    AND datlocprovider = 'i' AND datlocale = 'en-US-u-ka-shifted')
                AND NOT EXISTS (SELECT FROM pg_database WHERE datname NOT IN ('template0', 'template1', 'postgres', $1::name))
                AND NOT EXISTS (SELECT FROM pg_roles WHERE rolname <> 'postgres' AND left(rolname, 3) <> 'pg_')
                AND NOT EXISTS (SELECT FROM pg_stat_activity WHERE datname = current_database()
                    AND backend_type = 'client backend' AND pid <> pg_backend_pid())
                AND NOT EXISTS (SELECT FROM pg_namespace
                    WHERE nspname NOT IN ('pg_catalog', 'pg_toast', 'information_schema', 'public'))
                AND NOT EXISTS (SELECT FROM pg_class
                    WHERE relnamespace NOT IN ('pg_catalog'::regnamespace, 'pg_toast'::regnamespace, 'information_schema'::regnamespace))
                AND NOT EXISTS (SELECT FROM pg_depend
                    WHERE refclassid = 'pg_namespace'::regclass AND refobjid = 'public'::regnamespace)
                AND NOT EXISTS (SELECT FROM pg_extension WHERE extname <> 'plpgsql')
                AND NOT EXISTS (SELECT FROM pg_largeobject_metadata)
                AND NOT EXISTS (SELECT FROM pg_foreign_server)
                AND NOT EXISTS (SELECT FROM pg_event_trigger)
                AND NOT EXISTS (SELECT FROM pg_db_role_setting)
            """;
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue(database);
        Require(await command.ExecuteScalarAsync(token) is true);
    }

    private async Task CreatePrivateBucketAsync(CancellationToken token)
    {
        var config = new AmazonS3Config
        {
            ServiceURL = Endpoint.OriginalString,
            ForcePathStyle = true,
            UseHttp = true,
            AuthenticationRegion = "us-east-1",
            AllowAutoRedirect = false,
            MaxErrorRetry = 0,
            HttpClientFactory = new SetupClientFactory(bucket),
        };
        using var client = new AmazonS3Client(new BasicAWSCredentials(AccessKey, SecretKey), config);
        var before = await client.ListBucketsAsync(new ListBucketsRequest(), token);
        // SDK v4 represents an empty collection as null. Require the signed owner's response
        // and an explicit missing-bucket HEAD as independent checks before the only PUT.
        Require(before.HttpStatusCode == HttpStatusCode.OK && !string.IsNullOrEmpty(before.Owner?.Id) &&
            string.IsNullOrEmpty(before.ContinuationToken) && before.Buckets is null or { Count: 0 });
        try
        {
            await client.HeadBucketAsync(new HeadBucketRequest { BucketName = bucket }, token);
            throw new InvalidOperationException(Refusal);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            // Only a signed 404 permits creation. All conflicts and ownership errors propagate.
        }

        var created = await client.PutBucketAsync(new PutBucketRequest { BucketName = bucket }, token);
        Require(created.HttpStatusCode == HttpStatusCode.OK);
        var after = await client.ListBucketsAsync(new ListBucketsRequest(), token);
        Require(after.HttpStatusCode == HttpStatusCode.OK && after.Owner?.Id == before.Owner?.Id &&
            string.IsNullOrEmpty(after.ContinuationToken) && after.Buckets is [var own] && own.BucketName == bucket);
        var contents = await client.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket }, token);
        Require(contents.HttpStatusCode == HttpStatusCode.OK && contents.Name == bucket &&
            contents.IsTruncated == false && string.IsNullOrEmpty(contents.NextContinuationToken) &&
            contents.KeyCount == 0 && contents.S3Objects is null or { Count: 0 });

        using var anonymous = new HttpClient(DirectTransport()) { BaseAddress = Endpoint };
        using var denial = await anonymous.GetAsync(bucket + "?list-type=2", HttpCompletionOption.ResponseHeadersRead, token);
        Require(denial.StatusCode == HttpStatusCode.Forbidden);
    }

    internal static HttpClient IsolatedUpload(Uri url, Guid asset)
    {
        Require(url.IsAbsoluteUri && url.GetLeftPart(UriPartial.Authority) == StorageOrigin &&
            url.UserInfo.Length == 0 && url.Fragment.Length == 0 &&
            url.Query.Contains("X-Amz-Signature=", StringComparison.OrdinalIgnoreCase));
        // The two selected writes belong to the root tenant. A snapshot or a
        // retirement marker is not the object the uploader was authorized to stage.
        var parts = url.AbsolutePath.Split('/');
        Require(asset != Guid.Empty && parts.Length == 13 &&
            parts[1] == "ghayl-integration-test-uploads" && parts[2] == "staging" &&
            parts[3] == "tenants" && parts[4] == "root" && parts[5] == "pending" &&
            parts[^2] == asset.ToString("N", CultureInfo.InvariantCulture) && parts[^1].Length != 0);
        return new HttpClient(DirectTransport()) { Timeout = TimeSpan.FromSeconds(15) };
    }

    internal static async Task RequirePrivateObjectAsync(Uri url, Guid asset, CancellationToken token)
    {
        // The successful write immediately before this check establishes object existence.
        // A new client has no signing state, cookies, proxy credentials or automatic redirects.
        using var anonymous = IsolatedUpload(url, asset);
        var objectUri = new Uri(url.GetLeftPart(UriPartial.Path));
        using var response = await anonymous.GetAsync(objectUri, HttpCompletionOption.ResponseHeadersRead, token);
        Require(response.StatusCode == HttpStatusCode.Forbidden);
    }

    private static SocketsHttpHandler DirectTransport() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        ConnectTimeout = TimeSpan.FromSeconds(5),
    };

    // Scope this transport to setup. The host still resolves its original SDK clients.
    private sealed class SetupClientFactory(string bucketName) : Amazon.Runtime.HttpClientFactory
    {
        public override HttpClient CreateHttpClient(IClientConfig clientConfig) => new(new SignedSetupHandler(bucketName));
        public override bool UseSDKHttpClientCaching(IClientConfig clientConfig) => false;
        public override bool DisposeHttpClientsAfterUse(IClientConfig clientConfig) => true;
    }

    private sealed class SignedSetupHandler(string bucketName) : DelegatingHandler(DirectTransport())
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri;
            Require(uri is { IsAbsoluteUri: true } && uri.GetLeftPart(UriPartial.Authority) == StorageOrigin &&
                (request.Headers.Host is null || request.Headers.Host == uri.Authority) &&
                request.Headers.Authorization?.Scheme == "AWS4-HMAC-SHA256" &&
                (uri.AbsolutePath == "/" || uri.AbsolutePath == "/" + bucketName || uri.AbsolutePath == "/" + bucketName + "/"));
            var response = await base.SendAsync(request, cancellationToken);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                response.Dispose();
                throw new InvalidOperationException(Refusal);
            }
            return response;
        }
    }
}
#endif
