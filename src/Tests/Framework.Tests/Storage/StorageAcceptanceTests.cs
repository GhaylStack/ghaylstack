using GhaylStack.Framework.Core;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Local;
using Microsoft.AspNetCore.Hosting;
using NSubstitute;
using Xunit;

namespace GhaylStack.Framework.Tests.Storage;

public sealed class StorageAcceptanceTests
{
    [StoredName("Sample.Profile+V1")]
    private sealed class Avatar;

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    [Fact]
    public void AliasAndIssuedFileFormatAreStable()
    {
        const string name = "a b/ص:..\\c.PnG";
        const string sanitized = "a_b___.._c.PnG";
        Assert.Equal("sample_profile_v1", StorageUploadKeys.FolderFor<Avatar>());
        Assert.Equal(sanitized, StorageUploadKeys.SanitizeFileName(name));
        Assert.Throws<ArgumentException>(() => StorageUploadKeys.SanitizeFileName("  "));
        var key = StorageUploadKeys.NewKey<Avatar>(name);
        Assert.StartsWith("uploads/sample_profile_v1/", key, StringComparison.Ordinal);
        Assert.EndsWith("_" + sanitized, key, StringComparison.Ordinal);
        Assert.NotEqual(key, StorageUploadKeys.NewKey<Avatar>(name));
        Assert.True(StorageUploadKeys.IsUploadOf<Avatar>(key));
        Assert.True(StorageUploadKeys.IsUploadOf<Avatar>("/" + key));
        Assert.True(StorageUploadKeys.IsUploadOf<Avatar>("/namespace/public/" + key));
        Assert.True(StorageUploadKeys.IsUploadOf<Avatar>("https://cdn.example.invalid/static/public/" + key + "?v=2"));
        Assert.False(StorageUploadKeys.IsUploadOf<object>(key));
        Assert.False(StorageUploadKeys.IsUploadOf<Avatar>("uploads/sample_profile_v1/image.png"));
        Assert.False(StorageUploadKeys.IsUploadOf<Avatar>(key.Replace('/', '\\')));
        Assert.False(StorageUploadKeys.IsUploadOf<Avatar>("file://drive/" + key));
        Assert.False(StorageUploadKeys.IsUploadOf<Avatar>("https://example.invalid/x/%2e%2e/" + key));
        Assert.False(StorageUploadKeys.IsUploadOf<Avatar>("x:/" + key));
        Assert.False(StorageUploadKeys.IsUploadOf<Avatar>(key + "/"));
    }

    [Theory]
    [InlineData("/images/banner%20one.jpg", true)]
    [InlineData("https://cdn.example.invalid/avatar?v=4", true)]
    [InlineData("HTTP://cdn.example.invalid:8080/x", true)]
    [InlineData("javascript:alert(0)", false)]
    [InlineData("file:///tmp/upload.png", false)]
    [InlineData("data:image/png;base64,none", false)]
    [InlineData("https://account@cdn.example.invalid/avatar", false)]
    [InlineData("//cdn.example.invalid/avatar", false)]
    [InlineData("/static/../private/file", false)]
    [InlineData("https://cdn.example.invalid/%2E%2e/private/file", false)]
    [InlineData("/static/%252E%252e/private/file", false)]
    [InlineData("/static/%2Fprivate/x", false)]
    [InlineData("/static/%5cprivate/x", false)]
    [InlineData("/static/asset%3astream", false)]
    [InlineData("static/image.png", false)]
    [InlineData("https:///image.png", false)]
    [InlineData("/static\\image.png", false)]
    [InlineData(" ", false)]
    [InlineData(null, false)]
    public void ImageLinksCheckOriginalPathBeforeUriNormalization(string? link, bool accepted) =>
        Assert.Equal(accepted, ClientImageUrl.IsValid(link));

    [Fact]
    public void ImageUrlsAndFileTypesRespectContractLimits()
    {
        Assert.True(ClientImageUrl.IsValid("/" + new string('a', 2047)));
        Assert.False(ClientImageUrl.IsValid("/" + new string('a', 2048)));
        Assert.Equal(0, (int)FileType.Image);
        Assert.Equal(1, (int)FileType.Document);
        Assert.Equal(2, (int)FileType.Pdf);
        Assert.Throws<NotSupportedException>(() => FileTypeMetadata.GetRules(FileType.Document));
        Assert.Throws<NotSupportedException>(() => FileTypeMetadata.GetRules((FileType)41));
        Assert.Empty(new FileValidationRules().AllowedExtensions);
        Assert.False(FileSignatures.Matches(".jpg", null));
        Assert.False(FileSignatures.Matches(null, [1]));
    }

    [Theory]
    [InlineData(".ICO", "00000100")]
    [InlineData(".PNG", "89504E470D0A1A0A")]
    [InlineData(".JPEG", "FFD8FF")]
    [InlineData(".jpg", "FFD8FF")]
    [InlineData(".Pdf", "255044462D")]
    public void FileHeadersRequireTheWholeMatchingPrefix(string extension, string magic)
    {
        var bytes = Convert.FromHexString(magic);
        Assert.True(FileSignatures.Matches(extension, bytes));
        Assert.False(FileSignatures.Matches(extension, bytes[..^1]));
        Assert.False(FileSignatures.Matches(".txt", bytes));
        bytes[^1] ^= 1;
        Assert.False(FileSignatures.Matches(extension, bytes));
    }

    [Theory]
    [InlineData(FileType.Image, 5, "photo.JpG", "FFD8FF", "image/jpeg")]
    [InlineData(FileType.Pdf, 10, "note.PDF", "255044462D", "application/pdf")]
    public async Task InclusiveLimitAndStreamingRoundTrip(FileType type, int megabytes, string name,
        string prefix, string expectedType)
    {
        using var area = new StorageArea();
        var limit = megabytes * 1024 * 1024;
        var payload = new byte[limit];
        Convert.FromHexString(prefix).CopyTo(payload, 0);
        payload[^1] = 42;
        var request = new FileUploadRequest { FileName = name, ContentType = "text/html", Data = [.. payload] };
        var provider = area.Local;
        var key = await provider.UploadAsync<Avatar>(request, type, Stop);
        var head = Assert.IsType<StoredObjectMetadata>(await provider.HeadObjectAsync(key, Stop));
        Assert.Equal(limit, head.SizeBytes);
        Assert.Equal(expectedType, head.ContentType);
        Assert.Equal(TimeSpan.Zero, head.LastModified.Offset);
        Assert.Null(head.ETag);

        var item = await provider.DownloadAsync("/" + key, Stop);
        Assert.NotNull(item);
        Assert.Equal(Path.GetFileName(key), item.FileName);
        Assert.Equal(expectedType, item.ContentType);
        Assert.Equal(limit, item.ContentLength);
        await using (var source = item.Stream)
        {
            var actual = new byte[payload.Length];
            await source.ReadExactlyAsync(actual, Stop);
            Assert.True(payload.AsSpan().SequenceEqual(actual));
        }

        Assert.False(item.Stream.CanRead);
        request.Data.Add(0);
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.UploadAsync<Avatar>(request, type, Stop));
        Assert.Single(Directory.EnumerateFiles(area.Root, "*", SearchOption.AllDirectories));
        await provider.RemoveAsync(key, Stop);
        Assert.False(await provider.ExistsAsync(key, Stop));
    }

    [Fact]
    public async Task FallbackRootStillEnforcesTheHeaderAndFilesystemBoundaries()
    {
        using var area = new StorageArea();
        area.Environment.WebRootPath.Returns(string.Empty);
        var service = new LocalStorageService(area.Environment);
        var key = await service.UploadAsync<Avatar>(StorageArea.Image(), FileType.Image, Stop);
        Assert.True(File.Exists(Path.Combine(area.Root, key)));
        Assert.Null(await service.DownloadAsync(key + "/invalid-child", Stop));
        await Assert.ThrowsAsync<ArgumentException>(() => service.GenerateUploadUrlAsync(
            key, "image/jpeg\r\nInjected: yes", 4, TimeSpan.FromMinutes(1), Stop));
    }

    [Fact]
    public async Task UploadRejectionPrecedesAllWrites()
    {
        using var area = new StorageArea();
        var service = area.Local;
        Assert.Throws<ArgumentNullException>(() => new LocalStorageService(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => service.UploadAsync<Avatar>(null!, FileType.Image, Stop));
        foreach (var name in new[] { "no-extension", "payload.svg", "wrong.png", "empty.pdf" })
        {
            var file = new FileUploadRequest { FileName = name, ContentType = "image/png", Data = [0xff, 0xd8, 0xff] };
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.UploadAsync<Avatar>(file, FileType.Image, Stop));
        }

        Assert.Empty(Directory.EnumerateFileSystemEntries(area.Root));
    }

    [Fact]
    public async Task CopyCreatesParentsReplacesAtomicallyAndCanBeReversed()
    {
        using var area = new StorageArea();
        var storage = area.Local;
        var key = await storage.UploadAsync<Avatar>(StorageArea.Image(), FileType.Image, Stop);
        const string destination = "private/tenants/alpha/asset/target.bin";
        await storage.CopyAsync(key.Replace('/', '\\'), destination, Stop);
        var target = Path.Combine(area.Root, destination);
        var bytes = await File.ReadAllBytesAsync(target, Stop);
        Assert.Equal(StorageArea.Image().Data, bytes);
        await File.WriteAllBytesAsync(target, [7], Stop);
        await storage.CopyAsync(key, destination, Stop);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(target, Stop));
        await storage.RemoveAsync(key, Stop);
        await storage.CopyAsync(destination, key, Stop);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(area.Root, key), Stop));

        using var abort = new CancellationTokenSource();
        await abort.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => storage.CopyAsync(key, destination, abort.Token));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(target, Stop));
        Assert.Empty(Directory.EnumerateFiles(area.Root, "*.tmp", SearchOption.AllDirectories));
        await Assert.ThrowsAsync<FileNotFoundException>(() =>
            storage.CopyAsync("uploads/no-parent/missing", destination, Stop));
        await storage.RemoveAsync(destination, Stop);
        await storage.RemoveAsync(destination, Stop);
        Assert.Equal(0, await storage.GetSizeAsync(destination, Stop));
    }

    [Theory]
    [InlineData("")]
    [InlineData("index.html")]
    [InlineData("/private/../index.html")]
    [InlineData("public/%2e%2e/index.html")]
    [InlineData("uploads/%252e%252e/index.html")]
    [InlineData("uploads/./file")]
    [InlineData("uploads//file")]
    [InlineData("uploads/name./file")]
    [InlineData("uploads/name /file")]
    [InlineData("uploads/name:stream")]
    [InlineData("//server/uploads/file")]
    [InlineData("C:\\uploads\\file")]
    [InlineData("https://example.invalid/uploads/file")]
    public async Task UnmanagedNamesCannotReadCopyOrRemove(string key)
    {
        using var area = new StorageArea();
        var storage = area.Local;
        var index = Path.Combine(area.Root, "index.html");
        await File.WriteAllBytesAsync(index, [41], Stop);
        var valid = await storage.UploadAsync<Avatar>(StorageArea.Image(), FileType.Image, Stop);
        Assert.Null(await storage.DownloadAsync(key, Stop));
        Assert.Null(await storage.HeadObjectAsync(key, Stop));
        Assert.False(await storage.ExistsAsync(key, Stop));
        Assert.Equal(0, await storage.GetSizeAsync(key, Stop));
        await storage.RemoveAsync(key, Stop);
        await Assert.ThrowsAsync<ArgumentException>(() => storage.CopyAsync(key, valid, Stop));
        await Assert.ThrowsAsync<ArgumentException>(() => storage.CopyAsync(valid, key, Stop));
        Assert.Equal(41, Assert.Single(await File.ReadAllBytesAsync(index, Stop)));
    }

    [Fact]
    public async Task ADirectoryLinkCannotRedirectAnObjectOperation()
    {
        using var area = new StorageArea();
        var storage = area.Local;
        var key = await storage.UploadAsync<Avatar>(StorageArea.Image(), FileType.Image, Stop);
        var outside = Directory.CreateDirectory(Path.Combine(area.Scratch, "outside"));
        var marker = Path.Combine(outside.FullName, "marker");
        await File.WriteAllBytesAsync(marker, [19], Stop);
        var alias = Path.Combine(area.Root, "uploads", "link");
        try
        {
            Directory.CreateSymbolicLink(alias, outside.FullName);
        }
        catch (Exception error) when (OperatingSystem.IsWindows() && error is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("The Windows test process cannot create symbolic links.");
        }

        const string redirected = "uploads/link/marker";
        Assert.Null(await storage.DownloadAsync(redirected, Stop));
        Assert.False(await storage.ExistsAsync(redirected, Stop));
        await storage.RemoveAsync(redirected, Stop);
        await Assert.ThrowsAsync<ArgumentException>(() => storage.CopyAsync(redirected, key, Stop));
        await Assert.ThrowsAsync<ArgumentException>(() => storage.CopyAsync(key, redirected, Stop));
        Assert.Equal(19, Assert.Single(await File.ReadAllBytesAsync(marker, Stop)));
    }

    [Fact]
    public async Task OneUseUploadAndUnchangedPublicReference()
    {
        using var area = new StorageArea();
        var service = area.Local;
        const string key = "uploads/probe/file.png";
        var reference = await service.GenerateDownloadUrlAsync(key, TimeSpan.FromMinutes(1), cancellationToken: Stop);
        Assert.False(reference.IsAbsoluteUri);
        Assert.Equal("/" + key, reference.OriginalString);
        Assert.Equal("/" + key, service.BuildPublicUrl(key.Replace('/', '\\')));
        var upload = await service.GenerateUploadUrlAsync(key, "image/png", 12, TimeSpan.FromMinutes(1), Stop);
        Assert.Equal("local", upload.Url.Scheme);
        Assert.Equal("upload", upload.Url.Host);
        Assert.Equal("image/png", upload.RequiredHeaders["Content-Type"]);
        var store = LocalStorageService.SharedTokenStore;
        var token = upload.Url.AbsolutePath.TrimStart('/');
        var readers = Enumerable.Range(0, 50).Select(_ => Task.Run(() => store.Consume(token), Stop));
        var winner = Assert.Single((await Task.WhenAll(readers)).OfType<LocalPresignToken>());
        Assert.Equal(key, winner.StorageKey);
        Assert.Equal(12, winner.MaxBytes);
        Assert.Equal(upload.ExpiresAt, winner.ExpiresAt);
        Assert.Null(store.Consume(store.Issue(key, "image/png", 22, TimeSpan.FromSeconds(-1))));
        Assert.Null(store.Consume("unknown"));
    }
}

internal sealed class StorageArea : IDisposable
{
    private readonly DirectoryInfo _scratch = Directory.CreateTempSubdirectory("ghayl-storage-");
    internal string Scratch => _scratch.FullName;
    internal string Root { get; }
    internal IWebHostEnvironment Environment { get; }
    internal LocalStorageService Local { get; }

    internal StorageArea()
    {
        Root = Directory.CreateDirectory(Path.Combine(Scratch, "wwwroot")).FullName;
        Environment = Substitute.For<IWebHostEnvironment>();
        Environment.ContentRootPath.Returns(Scratch);
        Environment.WebRootPath.Returns(Root);
        Local = new LocalStorageService(Environment);
    }

    internal static FileUploadRequest Image() => new()
    {
        FileName = "avatar.jpg", ContentType = "application/octet-stream", Data = [0xff, 0xd8, 0xff, 42]
    };

    public void Dispose() => _scratch.Delete(recursive: true);
}
