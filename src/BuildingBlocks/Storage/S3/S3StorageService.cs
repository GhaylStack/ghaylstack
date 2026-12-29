using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage.DTOs;
using GhaylStack.Framework.Storage.Services;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GhaylStack.Framework.Storage.S3;

public sealed class S3StorageService : IStorageService
{
    internal const string PresignClientKey = "Ghayl.Storage.S3.Presign";

    private static readonly Action<ILogger, Exception?> DeleteFailure =
        LoggerMessage.Define(LogLevel.Warning, new EventId(1810, nameof(DeleteFailure)),
            "Object deletion could not be confirmed. Quota was retained.");

    private readonly IAmazonS3 _objects;
    private readonly IAmazonS3 _signer;
    private readonly ILogger<S3StorageService> _logger;
    private readonly S3ObjectKeys _keys;
    private readonly Protocol _protocol;

    internal IMultiTenantContextAccessor<AppTenantInfo>? TenantContext { get; init; }

    public S3StorageService(IAmazonS3 s3, [FromKeyedServices(PresignClientKey)] IAmazonS3 presignS3,
        IOptions<S3StorageOptions> options, ILogger<S3StorageService> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _keys = new S3ObjectKeys(options.Value);
        _objects = s3 ?? throw new ArgumentNullException(nameof(s3));
        _signer = presignS3 ?? throw new ArgumentNullException(nameof(presignS3));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _protocol = options.Value.PresignEndpoint?.StartsWith("http://", StringComparison.OrdinalIgnoreCase) == true
            ? Protocol.HTTP : Protocol.HTTPS;
    }

    private string? Resolve(string? key) => _keys.Resolve(key, StoragePath.TenantId(TenantContext));

    private string Require(string key, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(key))]
        string? argument = null) =>
        Resolve(key) ?? throw new ArgumentException("The object key is invalid.", argument);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1055",
        Justification = "The storage contract returns a durable string reference.")]
    public string BuildPublicUrl(string storageKey) =>
        _keys.PublicReference(Require(storageKey), StoragePath.TenantId(TenantContext));

    public async Task<string> UploadAsync<T>(FileUploadRequest request, FileType fileType,
        CancellationToken cancellationToken = default) where T : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        var file = ValidatedUpload.Create<T>(request, fileType);
        var key = Require(StorageVisibilityRoot.Public + file.Key);
        using var body = new MemoryStream(file.Bytes, writable: false);
        var response = await _objects.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _keys.Bucket,
            Key = key,
            ContentType = file.ContentType,
            InputStream = body,
            AutoCloseStream = false
        }, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response.HttpStatusCode);
        return _keys.PublicReference(key);
    }

    public async Task<FileDownloadResponse?> DownloadAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Resolve(path) is not { } key)
        {
            return null;
        }

        try
        {
            var response = await _objects.GetObjectAsync(new GetObjectRequest
            {
                BucketName = _keys.Bucket,
                Key = key
            }, cancellationToken).ConfigureAwait(false);
            return OpenDownload(key, response);
        }
        catch (AmazonS3Exception ex) when (IsMissing(ex))
        {
            return null;
        }
    }

    private static FileDownloadResponse OpenDownload(string key, GetObjectResponse response)
    {
        try
        {
            EnsureSuccess(response.HttpStatusCode);
            return new FileDownloadResponse
            {
                ContentLength = response.ContentLength,
                ContentType = ContentTypeOrDefault(response.Headers.ContentType),
                FileName = Path.GetFileName(key),
                Stream = new ResponseStream(response)
            };
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    public async Task<StoredObjectMetadata?> HeadObjectAsync(string storageKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Resolve(storageKey) is not { } key)
        {
            return null;
        }

        try
        {
            var response = await _objects.GetObjectMetadataAsync(new GetObjectMetadataRequest
            {
                BucketName = _keys.Bucket,
                Key = key
            }, cancellationToken).ConfigureAwait(false);
            EnsureSuccess(response.HttpStatusCode);
            var modified = response.LastModified?.ToUniversalTime() ?? DateTime.UnixEpoch;
            return new StoredObjectMetadata(response.ContentLength, ContentTypeOrDefault(response.Headers.ContentType),
                modified, response.ETag);
        }
        catch (AmazonS3Exception ex) when (IsMissing(ex))
        {
            return null;
        }
    }

    private static string ContentTypeOrDefault(string? type) =>
        string.IsNullOrWhiteSpace(type) ? "application/octet-stream" : type;

    private static bool IsMissing(AmazonS3Exception error) =>
        error.ErrorCode == "NoSuchKey" ||
        (error.StatusCode == HttpStatusCode.NotFound && error.ErrorCode != "NoSuchBucket");

    private static void EnsureSuccess(HttpStatusCode status)
    {
        if ((int)status is < 200 or >= 300)
        {
            throw new IOException("The object store rejected the operation.");
        }
    }

    public async Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default) =>
        await HeadObjectAsync(path, cancellationToken).ConfigureAwait(false) is not null;

    public async Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default) =>
        (await HeadObjectAsync(path, cancellationToken).ConfigureAwait(false))?.SizeBytes ?? 0;

    public async Task RemoveAsync(string path, CancellationToken cancellationToken = default) =>
        _ = await TryRemoveAsync(path, cancellationToken).ConfigureAwait(false);

    internal async Task<bool> TryRemoveAsync(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Resolve(path) is not { } key || _keys.IsStaging(key))
        {
            return false;
        }

        try
        {
            var response = await _objects.DeleteObjectAsync(new DeleteObjectRequest
            {
                BucketName = _keys.Bucket,
                Key = key
            }, cancellationToken).ConfigureAwait(false);
            EnsureSuccess(response.HttpStatusCode);
            return true;
        }
        catch (AmazonS3Exception ex) when (IsMissing(ex))
        {
            return false;
        }
        catch (Exception ex) when (ex is AmazonServiceException or AmazonClientException or HttpRequestException or IOException)
        {
            DeleteFailure(_logger, null);
            return false;
        }
    }

    public async Task CopyAsync(string sourceKey, string destinationKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = Require(sourceKey);
        var destination = Require(destinationKey);
        if (_keys.IsStaging(source) || _keys.IsStaging(destination))
        {
            throw new InvalidOperationException("Staging objects cannot be copied through ordinary storage.");
        }

        var response = await _objects.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = _keys.Bucket,
            SourceKey = source,
            DestinationBucket = _keys.Bucket,
            DestinationKey = destination
        }, cancellationToken).ConfigureAwait(false);
        EnsureSuccess(response.HttpStatusCode);
    }

    private string RequireUnmanaged(string storageKey)
    {
        var key = Require(storageKey);
        return !_keys.IsManaged(key) ? key :
            throw new InvalidOperationException("Direct grants are not permitted for managed objects.");
    }

    private string UploadTarget(string storageKey, string contentType, long maxBytes, TimeSpan ttl)
    {
        var tenantId = StoragePath.TenantId(TenantContext);
        if (tenantId is not null && ManagedUploadKeys.IsPending(storageKey, tenantId, maxBytes))
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(ttl, TimeSpan.Zero);
            S3UploadSnapshotStore.ValidateMediaType(storageKey, contentType);
            return Require(storageKey);
        }

        return RequireUnmanaged(storageKey);
    }

    public async Task<PresignedUploadUrl> GenerateUploadUrlAsync(string storageKey, string contentType, long maxBytes,
        TimeSpan ttl, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StoragePath.ValidateContentType(contentType);
        var expires = DateTimeOffset.UtcNow.Add(ttl);
        var request = new GetPreSignedUrlRequest
        {
            BucketName = _keys.Bucket,
            Key = UploadTarget(storageKey, contentType, maxBytes, ttl),
            Protocol = _protocol,
            Verb = HttpVerb.PUT,
            Expires = expires.UtcDateTime,
            ContentType = contentType
        };

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Content-Type"] = contentType };
        var pending = _keys.IsStaging(request.Key);
        if (pending)
        {
            // Bind the conditional header into the signature. Omitting it must invalidate a client PUT.
            request.Headers["If-None-Match"] = "*";
            headers.Add("If-None-Match", "*");
        }

        // S3 PUT grants cannot enforce a range of sizes. Finalization verifies the stored byte count.
        var url = await _signer.GetPreSignedURLAsync(request).WaitAsync(cancellationToken).ConfigureAwait(false);
        var signed = new Uri(url);
        if (pending && !BindsPendingHeaders(signed))
        {
            throw new InvalidOperationException("The signing provider did not bind the required upload headers.");
        }

        return new PresignedUploadUrl(signed, headers, expires);
    }

    private static bool BindsPendingHeaders(Uri url)
    {
        var query = QueryHelpers.ParseQuery(url.Query);
        if (!query.TryGetValue("X-Amz-SignedHeaders", out var fields) || fields.Count != 1 ||
            !query.TryGetValue("X-Amz-Signature", out var signature) || signature.Count != 1 ||
            string.IsNullOrWhiteSpace(signature[0]))
        {
            return false;
        }

        var names = fields.ToString().Split(';');
        return names.Contains("content-type", StringComparer.Ordinal) &&
            names.Contains("if-none-match", StringComparer.Ordinal) && names.Contains("host", StringComparer.Ordinal);
    }

    public async Task<Uri> GenerateDownloadUrlAsync(string storageKey, TimeSpan ttl,
        string? responseContentDisposition = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var request = new GetPreSignedUrlRequest
        {
            BucketName = _keys.Bucket,
            Key = RequireUnmanaged(storageKey),
            Protocol = _protocol,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(ttl)
        };

        if (!string.IsNullOrWhiteSpace(responseContentDisposition))
        {
            if (responseContentDisposition.Any(char.IsControl))
            {
                throw new ArgumentException("Invalid response disposition.", nameof(responseContentDisposition));
            }

            request.ResponseHeaderOverrides = new ResponseHeaderOverrides { ContentDisposition = responseContentDisposition };
        }

        var url = await _signer.GetPreSignedURLAsync(request).WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Uri(url);
    }

    // A response owns its transport resources as well as the body. Transfer that ownership to the consumer.
    private sealed class ResponseStream(GetObjectResponse response) : Stream
    {
        private readonly GetObjectResponse _owner = response;
        private int _disposed;
        private Stream Body
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed != 0, this);
                return _owner.ResponseStream;
            }
        }

        public override bool CanRead => _disposed == 0 && Body.CanRead;
        public override bool CanSeek => _disposed == 0 && Body.CanSeek;
        public override bool CanWrite => false;
        public override long Length => Body.Length;
        public override long Position { get => Body.Position; set => Body.Position = value; }
        public override void Flush() => Body.Flush();
        public override long Seek(long offset, SeekOrigin origin) => Body.Seek(offset, origin);
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => Body.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => Body.Read(buffer);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => Body.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => Body.ReadAsync(buffer, cancellationToken);

        protected override void Dispose(bool disposing)
        {
            if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _owner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
