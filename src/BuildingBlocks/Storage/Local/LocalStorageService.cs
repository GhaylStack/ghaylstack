using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage.DTOs;
using GhaylStack.Framework.Storage.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Net.Http.Headers;

namespace GhaylStack.Framework.Storage.Local;

public sealed class LocalStorageService : IStorageService
{
    private readonly LocalObjectPaths _paths;

    public LocalStorageService(IWebHostEnvironment environment)
    {
        _paths = LocalObjectPaths.For(environment);
    }

    internal IMultiTenantContextAccessor<AppTenantInfo>? TenantContext { get; init; }

    internal TenantAccessWindow Window { get; init; } = new(7);
    internal LocalUploadEndpoint? Uploads { get; init; }

    internal string? CurrentTenant => StoragePath.TenantId(TenantContext);

    internal string Root => _paths.Root;
    internal LocalObjectPaths Paths => _paths;

    internal string ActiveTenant()
    {
        if (TenantContext?.MultiTenantContext.TenantInfo is not { IsActive: true } selected ||
            !Window.Allows(selected, DateTime.UtcNow) || string.IsNullOrWhiteSpace(selected.Id))
        {
            throw new UnauthorizedAccessException("An active storage tenant is required.");
        }

        return selected.Id;
    }

    internal static LocalGrants<LocalDownloadGrant> Downloads { get; } = new();

    public static LocalPresignTokenStore SharedTokenStore { get; } = new();

    public async Task<string> UploadAsync<T>(FileUploadRequest request, FileType fileType,
        CancellationToken cancellationToken = default) where T : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        var file = ValidatedUpload.Create<T>(request, fileType);
        var target = Require(file.Key);
        using var source = new MemoryStream(file.Bytes, writable: false);
        await PublishAsync(source, target, false, cancellationToken).ConfigureAwait(false);
        return target.Key;
    }

    public Task<FileDownloadResponse?> DownloadAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Resolve(path) is not { } item)
        {
            return Task.FromResult<FileDownloadResponse?>(null);
        }

        try
        {
            return Task.FromResult<FileDownloadResponse?>(OpenDownload(item));
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return Task.FromResult<FileDownloadResponse?>(null);
        }
    }

    private static FileDownloadResponse OpenDownload(LocalObject item)
    {
        var input = OpenRead(item);
        try
        {
            return new FileDownloadResponse
            {
                Stream = input,
                FileName = Path.GetFileName(item.Path),
                ContentLength = input.Length,
                ContentType = ValidatedUpload.MimeType(item.Key)
            };
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    private static FileStream OpenRead(LocalObject item) =>
        new(item.Path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

    public Task<StoredObjectMetadata?> HeadObjectAsync(string storageKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Resolve(storageKey) is { } item)
        {
            try
            {
                var file = new FileInfo(item.Path);
                return Task.FromResult<StoredObjectMetadata?>(new StoredObjectMetadata(file.Length,
                    ValidatedUpload.MimeType(item.Key), file.LastWriteTimeUtc, null));
            }
            catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return Task.FromResult<StoredObjectMetadata?>(null);
            }
        }

        return Task.FromResult<StoredObjectMetadata?>(null);
    }

    public async Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default) =>
        await HeadObjectAsync(path, cancellationToken).ConfigureAwait(false) is not null;

    public async Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default) =>
        (await HeadObjectAsync(path, cancellationToken).ConfigureAwait(false))?.SizeBytes ?? 0;

    public async Task RemoveAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Resolve(path) is { } item)
        {
            if (LocalObjectPaths.IsStaging(item.Key))
            {
                throw new InvalidOperationException("Use unmetered upload retirement for staging keys.");
            }

            using var fence = await LocalObjectFence.EnterAsync(_paths, item, cancellationToken).ConfigureAwait(false);
            _paths.CheckTarget(item);
            StoragePath.RequireTenant(item.Key, CurrentTenant);
            try
            {
                File.Delete(item.Path);
            }
            catch (DirectoryNotFoundException)
            {
                // The object is already absent.
            }
        }
    }

    public async Task CopyAsync(string sourceKey, string destinationKey, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = Require(sourceKey);
        var destination = Require(destinationKey);
        if (LocalObjectPaths.IsStaging(source.Key) || LocalObjectPaths.IsStaging(destination.Key))
        {
            throw new InvalidOperationException("Staging keys require protected promotion.");
        }

        try
        {
            using var input = OpenRead(source);
            await PublishAsync(input, destination, true, cancellationToken).ConfigureAwait(false);
        }
        catch (DirectoryNotFoundException ex) when (!File.Exists(source.Path))
        {
            throw new FileNotFoundException("The source object does not exist.", ex);
        }
    }

    private async Task PublishAsync(Stream source, LocalObject target, bool replace, CancellationToken cancellationToken)
    {
        var folder = Directory.CreateDirectory(Path.GetDirectoryName(target.Path)!);
        _paths.CheckTarget(target);
        var temporary = Path.Combine(folder.FullName, $".{Guid.NewGuid():N}.tmp");
        var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
            FileShare.None, 81920, FileOptions.Asynchronous);
        try
        {
            using (output)
            {
                await source.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            using var fence = await LocalObjectFence.EnterAsync(_paths, target, cancellationToken).ConfigureAwait(false);
            _paths.CheckTarget(target);
            StoragePath.RequireTenant(target.Key, CurrentTenant);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, target.Path, replace);
        }
        catch
        {
            if (_paths.IsSafe(temporary))
            {
                File.Delete(temporary);
            }

            throw;
        }
    }

    public Task<PresignedUploadUrl> GenerateUploadUrlAsync(string storageKey, string contentType, long maxBytes,
        TimeSpan ttl, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = Require(storageKey).Key;
        StoragePath.ValidateContentType(contentType);
        if (LocalObjectPaths.IsManagedFile(key))
        {
            var tenant = ActiveTenant();
            if (storageKey != key || !ManagedUploadKeys.IsPending(key, tenant, maxBytes) ||
                !ValidatedUpload.MimeType(key).Equals(contentType, StringComparison.OrdinalIgnoreCase))
            {
                throw new UnauthorizedAccessException("Only pending assets can receive a managed upload grant.");
            }

            if (Uploads is { Enabled: true })
            {
                return Task.FromResult(Uploads.Issue(Root, tenant, key, contentType, maxBytes, ttl));
            }
        }

        var token = SharedTokenStore.Issue(key, contentType, maxBytes, ttl, out var expiresAt);
        var url = new Uri($"local://upload/{token}");
        return Task.FromResult(new PresignedUploadUrl(url,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["Content-Type"] = contentType },
            expiresAt));
    }

    public Task<Uri> GenerateDownloadUrlAsync(string storageKey, TimeSpan ttl, string? responseContentDisposition = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = Require(storageKey).Key;
        if (LocalObjectPaths.IsManagedFile(key))
        {
            throw new UnauthorizedAccessException("Managed downloads require current file authorization.");
        }

        if (!LocalObjectPaths.IsPrivate(key))
        {
            return Task.FromResult(new Uri(StoragePath.RootedUrl(key), UriKind.Relative));
        }

        var disposition = "attachment";
        if (!string.IsNullOrWhiteSpace(responseContentDisposition))
        {
            if (responseContentDisposition.Any(char.IsControl) ||
                !ContentDispositionHeaderValue.TryParse(responseContentDisposition, out var parsed) ||
                !IsDownloadDisposition(parsed.DispositionType.Value))
            {
                throw new ArgumentException("Unsupported download disposition.", nameof(responseContentDisposition));
            }

            disposition = parsed.ToString();
        }

        var grant = new LocalDownloadGrant(Root, key, CurrentTenant, disposition);
        var token = Downloads.Issue(grant, DateTimeOffset.UtcNow.Add(ttl));
        return Task.FromResult(new Uri($"{LocalDownloadExtensions.Route}?grant={token}", UriKind.Relative));
    }

    private static bool IsDownloadDisposition(string? type) =>
        string.Equals(type, "inline", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(type, "attachment", StringComparison.OrdinalIgnoreCase);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1055",
        Justification = "The storage contract returns a durable string reference.")]
    public string BuildPublicUrl(string storageKey)
    {
        var key = Require(storageKey).Key;
        return LocalObjectPaths.IsPrivate(key)
            ? throw new InvalidOperationException("Private objects require an authorized download.")
            : StoragePath.RootedUrl(key);
    }

    private LocalObject Require(string key, [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(key))]
        string? argument = null) =>
        Resolve(key) ?? throw new ArgumentException("The local storage key is invalid.", argument);

    private LocalObject? Resolve(string? path)
    {
        var item = _paths.Resolve(path, CurrentTenant);
        if (item is not null && LocalObjectPaths.IsStaging(item.Key) &&
            (path != item.Key || !ManagedUploadKeys.IsProtectedStaging(item.Key, ActiveTenant())))
        {
            throw new UnauthorizedAccessException("Invalid staging object reference.");
        }

        return item;
    }
}

internal sealed record LocalObject(string Key, string Path);

internal sealed class LocalObjectPaths(string root)
{
    private static readonly StringComparison Comparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));

    internal static LocalObjectPaths For(IWebHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        var path = string.IsNullOrWhiteSpace(environment.WebRootPath)
            ? Path.Combine(environment.ContentRootPath, "wwwroot") : environment.WebRootPath;
        return new LocalObjectPaths(path);
    }

    internal string Root => _root;

    internal static bool IsPrivate(string key)
    {
        var first = key.Split('/', 2)[0];
        return first.Equals("staging", StringComparison.OrdinalIgnoreCase) ||
            first.Equals("private", StringComparison.OrdinalIgnoreCase) ||
            first.Equals("tenants", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsStaging(string key) =>
        key.StartsWith("staging/", StringComparison.OrdinalIgnoreCase);

    internal static bool IsManagedFile(string key) =>
        IsStaging(key) || key.StartsWith("tenants/", StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("public/tenants/", StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("private/tenants/", StringComparison.OrdinalIgnoreCase);

    internal LocalObject? Resolve(string? path, string? tenant)
    {
        if (path is not { Length: > 0 and <= 4096 } || path[0] == '\\' ||
            !StoragePath.TryParse(path.Replace('\\', '/'), out var key, out var origin) || origin is not null ||
            !HasManagedRoot(key) || key.Split('/').Any(IsInvalidFileName))
        {
            return null;
        }

        StoragePath.RequireTenant(key, tenant);
        if (IsStaging(key) && (tenant is null || key != path || !ManagedUploadKeys.IsProtectedStaging(key, tenant)))
        {
            throw new UnauthorizedAccessException("An exact tenant staging key is required.");
        }

        var fullName = Path.GetFullPath(key, _root);
        if (!IsSafe(fullName))
        {
            return null;
        }

        var item = new LocalObject(key, fullName);
        if (IsManagedFile(key))
        {
            CheckSpelling(item);
        }

        return item;
    }

    private static bool HasManagedRoot(string key) =>
        key.StartsWith(StorageUploadKeys.UploadBasePath + "/", Comparison) ||
        key.StartsWith(StorageVisibilityRoot.Public, Comparison) ||
        key.StartsWith(StorageVisibilityRoot.Private, Comparison) ||
        key.StartsWith("staging/", StringComparison.Ordinal) ||
        key.StartsWith("tenants/", Comparison);

    private static bool IsInvalidFileName(string segment)
    {
        if (segment.Length > 255)
        {
            return true;
        }

        if (!OperatingSystem.IsWindows())
        {
            return System.Text.Encoding.UTF8.GetByteCount(segment) > 255;
        }

        var stem = segment.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is "AUX" or "PRN" or "CON" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && stem[..3] is "COM" or "LPT" && stem[3] is >= '0' and <= '9' or '¹' or '²' or '³');
    }

    internal bool HasRegularFile(LocalObject item)
    {
        CheckSpelling(item);
        try
        {
            var attributes = File.GetAttributes(item.Path);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
            {
                throw new IOException("Protected storage requires a regular file.");
            }

            return true;
        }
        catch (IOException missing) when (missing is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }

    internal void CheckSpelling(LocalObject item)
    {
        CheckTarget(item);
        var parent = _root;
        foreach (var segment in item.Key.Split('/'))
        {
            if (!Directory.Exists(parent))
            {
                return;
            }

            var found = Directory.EnumerateFileSystemEntries(parent, segment, SearchOption.TopDirectoryOnly)
                .FirstOrDefault();
            if (found is null)
            {
                return;
            }

            if (!Path.GetFileName(found).Equals(segment, StringComparison.Ordinal))
            {
                throw new UnauthorizedAccessException("A protected path segment has an alternate spelling.");
            }

            parent = found;
        }
    }

    internal void CheckTarget(LocalObject item)
    {
        if (!IsSafe(item.Path))
        {
            throw new IOException("The destination is no longer a managed storage path.");
        }
    }

    internal bool IsSafe(string path, bool allowDirectory = false)
    {
        var relative = Path.GetRelativePath(_root, path);
        if (Path.IsPathRooted(relative) || relative.StartsWith("..", Comparison))
        {
            return false;
        }

        var current = _root;
        if (InvalidEntry(current, leaf: false, allowDirectory: true))
        {
            return false;
        }

        foreach (var segment in relative.Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);
            if (InvalidEntry(current, current.Equals(path, Comparison), allowDirectory))
            {
                return false;
            }
        }

        return true;
    }

    private static bool InvalidEntry(string path, bool leaf, bool allowDirectory)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            var directory = (attributes & FileAttributes.Directory) != 0;
            return (attributes & FileAttributes.ReparsePoint) != 0 ||
                (leaf ? directory && !allowDirectory : !directory);
        }
        catch (IOException ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }
}
