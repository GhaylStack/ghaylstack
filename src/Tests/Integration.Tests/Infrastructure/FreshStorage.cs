using Amazon.S3;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Local;
using GhaylStack.Framework.Storage.S3;
using GhaylStack.Framework.Storage.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace GhaylStack.Tests.Fresh;

/// <summary>Test-only ownership check shared by both disposable hosts.</summary>
internal static class FreshStorage
{
    private const string SigningClient = "Ghayl.Storage.S3.Presign";

    internal static void RequireLoopback(string location)
    {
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
