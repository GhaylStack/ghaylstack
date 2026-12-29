using System.Buffers;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Services;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Storage.S3;

/// <summary>Unmetered, server-only publication and staging cleanup for an authorized Files operation.</summary>
internal sealed class S3UploadSnapshotStore : IUploadSnapshotStore, IUploadRetirementStore, IHistoricalRetirementStore
{
    private const string AttemptHeader = "x-amz-meta-ghayl-write-id";
    private readonly IAmazonS3 _objects;
    private readonly S3ObjectKeys _keys;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenants;

    public S3UploadSnapshotStore(IAmazonS3 objects, IOptions<S3StorageOptions> options,
        IMultiTenantContextAccessor<AppTenantInfo> tenants)
    {
        ArgumentNullException.ThrowIfNull(options);
        _objects = objects ?? throw new ArgumentNullException(nameof(objects));
        _keys = new S3ObjectKeys(options.Value);
        _tenants = tenants ?? throw new ArgumentNullException(nameof(tenants));
    }

    public Task<bool> TryCreateAsync(string destinationKey, Stream content, long sizeBytes, string contentType,
        CancellationToken cancellationToken) =>
        CreateAsync(destinationKey, content, sizeBytes, contentType, false, cancellationToken);

    async Task<bool> IHistoricalRetirementStore.TrySaveProofAsync(string key, ReadOnlyMemory<byte> proof,
        CancellationToken cancellationToken)
    {
        using var stream = HistoricalObject.OpenProof(proof);
        return await CreateAsync(key, stream, stream.Length, HistoricalObject.ProofMedia, true, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<bool> CreateAsync(string destinationKey, Stream content, long sizeBytes, string contentType,
        bool proof, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(content);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizeBytes);
        var tenant = CurrentTenant();
        if (proof ? !ManagedUploadKeys.IsMoveProof(destinationKey, tenant) :
            !ManagedUploadKeys.IsSnapshot(destinationKey, tenant) && !ManagedUploadKeys.IsFinal(destinationKey, tenant))
        {
            throw new ArgumentException("Invalid protected upload destination.", nameof(destinationKey));
        }

        ValidateMediaType(destinationKey, contentType);
        var key = Resolve(destinationKey, tenant);
        // Verify EOF before S3 can publish anything. SDK retries only rewind our own private copy.
        await using var body = CreateBuffer(sizeBytes);
        var checksum = await PrepareAsync(content, body, sizeBytes, cancellationToken).ConfigureAwait(false);
        var attempt = Guid.NewGuid().ToString("N");
        var request = new PutObjectRequest
        {
            BucketName = _keys.Bucket,
            Key = key,
            IfNoneMatch = "*",
            ContentType = contentType,
            ChecksumSHA256 = checksum,
            InputStream = body,
            AutoCloseStream = false,
            AutoResetStreamPosition = false,
            UseChunkEncoding = false
        };
        request.Headers.ContentLength = sizeBytes;
        request.Metadata.Add(AttemptHeader, attempt);

        RequireCurrent(tenant, cancellationToken);
        try
        {
            var result = await _objects.PutObjectAsync(request, cancellationToken).ConfigureAwait(false);
            RequireCurrent(tenant, cancellationToken);
            if (result.HttpStatusCode != HttpStatusCode.OK ||
                (result.Size is { } size && size != sizeBytes) ||
                (result.ChecksumSHA256 is { } digest && digest != checksum))
            {
                throw new IOException("The upload was not conclusively acknowledged.");
            }

            return true;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed &&
            ex.ErrorCode == "PreconditionFailed")
        {
            // The SDK may have retried a successful PUT whose acknowledgement was lost.
            // A matching marker is an uncertain write, never evidence of a competing writer.
            var current = await InspectAsync(key, tenant, cancellationToken).ConfigureAwait(false);
            if (current is null || current.Metadata[AttemptHeader] == attempt)
            {
                throw new IOException("The conditional upload outcome could not be established.");
            }

            return false;
        }
    }

    public Task RemoveStagingAsync(string stagingKey, CancellationToken cancellationToken) =>
        DiscardAsync(stagingKey, false, cancellationToken);

    Task IHistoricalRetirementStore.DiscardProofAsync(string key, CancellationToken cancellationToken) =>
        DiscardAsync(key, true, cancellationToken);

    private async Task DiscardAsync(string stagingKey, bool proof, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = CurrentTenant();
        if (proof ? !ManagedUploadKeys.IsMoveProof(stagingKey, tenant) : !ManagedUploadKeys.IsStaging(stagingKey, tenant))
        {
            throw new ArgumentException("Invalid staging object.", nameof(stagingKey));
        }

        var key = Resolve(stagingKey, tenant);
        var current = await InspectAsync(key, tenant, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return;
        }

        if (!await DeleteVersionAsync(key, tenant, RequireValidator(current), proof ? current.VersionId : null,
            cancellationToken).ConfigureAwait(false))
        {
            throw new IOException("The staging object changed before removal.");
        }
    }

    Task<string?> IHistoricalRetirementStore.GenerationAsync(string key, long sizeBytes,
        CancellationToken cancellationToken) => InspectGenerationAsync(key, sizeBytes, false, cancellationToken);

    Task<string?> IHistoricalRetirementStore.SuccessorGenerationAsync(string key, long sizeBytes,
        CancellationToken cancellationToken) => InspectGenerationAsync(key, sizeBytes, true, cancellationToken);

    private async Task<string?> InspectGenerationAsync(string key, long sizeBytes, bool successor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sizeBytes);
        var tenant = CurrentTenant();
        HistoricalObject.RequireKey(key, tenant, successor);
        var physical = Resolve(key, tenant);
        var current = await InspectAsync(physical, tenant, cancellationToken).ConfigureAwait(false);
        return current?.ContentLength == sizeBytes ? Generation(physical, current, sizeBytes) : null;
    }

    private string Generation(string physical, GetObjectMetadataResponse current, long sizeBytes)
    {
        if (current.LastModified is not { } modified || modified == default ||
            current.VersionId is not null && string.IsNullOrWhiteSpace(current.VersionId))
        {
            throw new IOException("Historical object metadata is incomplete.");
        }

        return HistoricalObject.Generation(_keys.Bucket + "/" + physical, sizeBytes,
            modified.ToUniversalTime().Ticks, RequireValidator(current), current.VersionId);
    }

    public Task<bool> TryRetireAsync(string key, long sizeBytes, ReadOnlyMemory<byte> sha256,
        CancellationToken cancellationToken) => RetireAsync(key, null, sizeBytes, sha256, cancellationToken);

    Task<bool> IHistoricalRetirementStore.TryRetireHistoricalAsync(string key, string generation, long sizeBytes,
        ReadOnlyMemory<byte> sha256, CancellationToken cancellationToken)
    {
        HistoricalObject.RequireGeneration(generation);
        return RetireAsync(key, generation, sizeBytes, sha256, cancellationToken);
    }

    private async Task<bool> RetireAsync(string key, string? generation, long sizeBytes,
        ReadOnlyMemory<byte> sha256, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = CurrentTenant();
        if (generation is not null)
        {
            HistoricalObject.RequireKey(key, tenant);
        }

        var digest = RetirementContent.Validate(generation is null ? key : "public/" + key, tenant, sizeBytes, sha256);
        var physical = Resolve(key, tenant);
        var current = await InspectAsync(physical, tenant, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return true;
        }

        if (current.ContentLength != sizeBytes ||
            generation is not null && generation != Generation(physical, current, sizeBytes))
        {
            return false;
        }

        var tag = RequireValidator(current);
        RequireCurrent(tenant, cancellationToken);
        try
        {
            using var response = await _objects.GetObjectAsync(new GetObjectRequest
            {
                BucketName = _keys.Bucket,
                Key = physical,
                EtagToMatch = tag,
                VersionId = current.VersionId
            }, cancellationToken).ConfigureAwait(false);
            if (response.HttpStatusCode != HttpStatusCode.OK)
            {
                throw new IOException("The retirement read was not acknowledged.");
            }

            if (response.ContentLength != sizeBytes || response.ETag != tag ||
                response.VersionId != current.VersionId ||
                !await RetirementContent.MatchesAsync(response.ResponseStream, sizeBytes, digest, cancellationToken)
                    .ConfigureAwait(false))
            {
                return false;
            }
        }
        catch (AmazonS3Exception ex) when (MissingObject(ex) || PreconditionFailed(ex))
        {
            return await InspectAsync(physical, tenant, cancellationToken).ConfigureAwait(false) is null;
        }

        if (generation is not null)
        {
            // A versioned GET can succeed after a newer version has become current.
            var latest = await InspectAsync(physical, tenant, cancellationToken).ConfigureAwait(false);
            if (latest is null)
            {
                return true;
            }

            if (latest.ContentLength != sizeBytes || generation != Generation(physical, latest, sizeBytes))
            {
                return false;
            }
        }

        return await DeleteVersionAsync(physical, tenant, tag, current.VersionId, cancellationToken).ConfigureAwait(false);
    }

    private static string RequireValidator(GetObjectMetadataResponse current)
    {
        if (!EntityTagHeaderValue.TryParse(current.ETag, out var validator) || validator.IsWeak || validator.Tag == "*")
        {
            throw new IOException("The object has no strong conditional deletion validator.");
        }

        return validator.Tag;
    }

    private static bool PreconditionFailed(AmazonS3Exception ex) =>
        ex.StatusCode == HttpStatusCode.PreconditionFailed && ex.ErrorCode == "PreconditionFailed";

    private async Task<bool> DeleteVersionAsync(string key, string tenant, string tag, string? version,
        CancellationToken cancellationToken)
    {
        RequireCurrent(tenant, cancellationToken);
        try
        {
            var result = await _objects.DeleteObjectAsync(new DeleteObjectRequest
            {
                BucketName = _keys.Bucket,
                Key = key,
                IfMatch = tag,
                VersionId = version
            }, cancellationToken).ConfigureAwait(false);
            if (result.HttpStatusCode is not (HttpStatusCode.NoContent or HttpStatusCode.OK))
            {
                throw new IOException("The conditional deletion was not acknowledged.");
            }
        }
        catch (AmazonS3Exception ex) when (MissingObject(ex) || PreconditionFailed(ex))
        {
            return await InspectAsync(key, tenant, cancellationToken).ConfigureAwait(false) is null;
        }

        var remaining = await InspectAsync(key, tenant, cancellationToken).ConfigureAwait(false);
        if (remaining is null)
        {
            return true;
        }

        if (remaining.ETag != tag || (version is not null && remaining.VersionId != version))
        {
            return false;
        }

        throw new IOException("Conditional removal could not be verified.");
    }

    private async Task<GetObjectMetadataResponse?> InspectAsync(string key, string tenant, CancellationToken token)
    {
        RequireCurrent(tenant, token);
        try
        {
            var result = await _objects.GetObjectMetadataAsync(new GetObjectMetadataRequest
            {
                BucketName = _keys.Bucket,
                Key = key
            }, token).ConfigureAwait(false);
            RequireCurrent(tenant, token);
            return result.HttpStatusCode == HttpStatusCode.OK ? result :
                throw new IOException("The object state could not be verified.");
        }
        catch (AmazonS3Exception ex) when (MissingObject(ex))
        {
            RequireCurrent(tenant, token);
            return null;
        }
    }

    private static bool MissingObject(AmazonS3Exception error) =>
        error.StatusCode == HttpStatusCode.NotFound && error.ErrorCode is "NoSuchKey" or "NotFound" or "404";

    private string CurrentTenant() =>
        _tenants.MultiTenantContext.TenantInfo is { IsActive: true } tenant && !string.IsNullOrWhiteSpace(tenant.Id)
            ? tenant.Id : throw new UnauthorizedAccessException("An active tenant is required for protected storage.");

    private void RequireCurrent(string tenant, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (CurrentTenant() != tenant)
        {
            throw new UnauthorizedAccessException("The active storage tenant changed.");
        }
    }

    private string Resolve(string logical, string tenant) => _keys.Resolve(logical, tenant) ??
        throw new ArgumentException("The protected object key is invalid.", nameof(logical));

    internal static void ValidateMediaType(string key, string contentType)
    {
        StoragePath.ValidateContentType(contentType);
        if (!string.Equals(ValidatedUpload.MimeType(key), contentType, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Unexpected upload media type.", nameof(contentType));
        }
    }

    private static Stream CreateBuffer(long size)
    {
        if (size <= 1024 * 1024)
        {
            return new MemoryStream((int)size);
        }

        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None,
            Options = FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return new FileStream(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), options);
    }

    private static async Task<string> PrepareAsync(Stream content, Stream body, long size, CancellationToken token)
    {
        using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            long remaining = size;
            while (remaining > 0)
            {
                token.ThrowIfCancellationRequested();
                int count = (int)Math.Min(remaining, buffer.Length);
                int read = await content.ReadAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                if (read <= 0 || read > count)
                {
                    throw new EndOfStreamException("Unexpected upload length.");
                }

                digest.AppendData(buffer, 0, read);
                await body.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                remaining -= read;
            }

            if (await content.ReadAsync(buffer.AsMemory(0, 1), token).ConfigureAwait(false) != 0)
            {
                throw new InvalidDataException("Unexpected upload length.");
            }

            body.Position = 0;
            return Convert.ToBase64String(digest.GetHashAndReset());
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }
}
