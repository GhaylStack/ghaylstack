using System.Security.Cryptography;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage.DTOs;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Framework.Storage;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Jobs.Cleanup;
using GhaylStack.Modules.Files.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace Files.Tests.Services;

internal sealed class RelocationFixture : IDisposable
{
    internal const string Tenant = "relocation";
    internal const string OtherTenant = "relocationother";
    internal const string MediaType = "application/pdf";
    internal const string Leaf = "manual.pdf";
    internal static CancellationToken Token => TestContext.Current.CancellationToken;
    internal static byte[] Body => [37, 80, 68, 70, 10, 19, 8, 2];

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Host _host = new();
    internal Guid Id { get; } = Guid.NewGuid();
    internal Store Storage { get; } = new();
    internal Outbox Writer { get; } = new();
    internal Capture Logger { get; } = new();
    internal TestClock Clock { get; } = new();
    internal string OldKey => Key(Tenant, Visibility.Private);
    internal string HistoricalKey => OldKey[OldKey.IndexOf("tenants/", StringComparison.Ordinal)..];
    internal string NewKey => Key(Tenant, Visibility.Public);

    internal string Key(string tenant, Visibility visibility) =>
        StorageKeyBuilder.Build(tenant, "MyFiles", Id, Leaf, Clock.Origin, visibility);

    internal static StaticMultiTenantContextAccessor<AppTenantInfo> Accessor(string tenant) =>
        new(new AppTenantInfo(tenant, tenant, "Relocation tests")
        {
            IsActive = true,
            ValidUpto = DateTime.UtcNow.AddYears(2),
            ConnectionString = string.Empty
        });

    internal FilesDbContext Open(string tenant = Tenant, IInterceptor? interceptor = null)
    {
        var builder = new DbContextOptionsBuilder<FilesDbContext>().UseSqlite(_connection);
        if (interceptor is not null)
            builder.AddInterceptors(interceptor);
        return new FilesDbContext(Accessor(tenant), builder.Options, Options.Create(new DatabaseOptions()), _host);
    }

    internal async Task InitializeAsync()
    {
        await _connection.OpenAsync(Token).ConfigureAwait(false);
        using var db = Open();
        await db.Database.EnsureCreatedAsync(Token).ConfigureAwait(false);
    }

    internal async Task<FileAsset> SeedAsync(string tenant = Tenant, string? key = null,
        Visibility visibility = Visibility.Private, Guid? id = null, bool deleted = false)
    {
        using var db = Open(tenant);
        var file = FileAsset.CreatePending(id ?? Id, "MyFiles", null, Leaf, Leaf, MediaType,
            Body.Length, key ?? Key(tenant, visibility), visibility, "test-uploader", Clock.Origin.AddHours(1));
        file.MarkAvailable(Body.Length, ScanStatus.Clean);
        db.FileAssets.Add(file);
        if (deleted)
            db.Entry(file).Property<bool>("IsDeleted").CurrentValue = true;
        await db.SaveChangesAsync(Token).ConfigureAwait(false);
        return file;
    }

    internal async Task<FileAsset?> ReadAsync(string tenant = Tenant, Guid? id = null)
    {
        using var db = Open(tenant);
        var sought = id ?? Id;
        return await db.FileAssets.AsNoTracking().SingleOrDefaultAsync(f => f.Id == sought, Token).ConfigureAwait(false);
    }

    internal UploadCleanupOptions Settings(bool historical = false) => new()
    {
        ExclusiveHistoricalWriters = historical,
        CreateOnlyPendingUploads = true,
        EnforcedSinceUtc = Clock.Origin.AddMinutes(-10),
        MaximumGrantLifetime = TimeSpan.FromHours(2),
        MaximumRequestDuration = TimeSpan.FromHours(1),
        ClockSkewAllowance = TimeSpan.Zero
    };

    internal FileStorageRelocator Create(FilesDbContext db, bool known = true, bool canRetire = true,
        IMultiTenantContextAccessor<AppTenantInfo>? selection = null, bool historical = false) =>
        new(db, Storage, Writer, selection ?? Accessor(Tenant), Logger, Storage, canRetire ? Storage : null,
            known ? Options.Create(Settings(historical)) : null, Storage, _host, Clock);

    internal static void SameRow(FileAsset expected, FileAsset? actual)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.Id, actual.Id);
        Assert.Equal(expected.Visibility, actual.Visibility);
        Assert.Equal(expected.Status, actual.Status);
        Assert.Equal(expected.ScanStatus, actual.ScanStatus);
        Assert.Equal(expected.SizeBytes, actual.SizeBytes);
        Assert.Equal(expected.OwnerType, actual.OwnerType);
        Assert.Equal(expected.OwnerId, actual.OwnerId);
        Assert.Equal(expected.UpdatedAtUtc, actual.UpdatedAtUtc);
        SameKey(expected.StorageKey, actual.StorageKey);
        Assert.Equal(expected.FileName, actual.FileName);
        Assert.Equal(expected.OriginalFileName, actual.OriginalFileName);
    }

    internal static void SameKey(string expected, string? actual) =>
        Assert.True(expected.AsSpan().SequenceEqual(actual.AsSpan()), "Unexpected storage reference.");

    internal static bool Publish(FileAsset asset)
    {
        asset.ChangeVisibility(Visibility.Public);
        return true;
    }

    internal async Task<FileAsset> PrepareAsync(string? key = null, Visibility visibility = Visibility.Private)
    {
        await InitializeAsync().ConfigureAwait(false);
        var before = await SeedAsync(key: key, visibility: visibility).ConfigureAwait(false);
        Storage.Objects.Add(before.StorageKey, Body);
        return before;
    }

    internal FileStorageKeyChangedIntegrationEvent AssertEvent(FileAsset before, FileAsset committed,
        IStorageService? provider = null)
    {
        var change = Assert.Single(Writer.Attempts);
        Assert.NotEqual(Guid.Empty, change.Id);
        Assert.Equal(Tenant, change.TenantId);
        Assert.Equal(Id, change.FileAssetId);
        Assert.Equal("Files", change.Source);
        Assert.False(string.IsNullOrWhiteSpace(change.CorrelationId));
        Assert.Equal(DateTimeKind.Utc, change.OccurredOnUtc.Kind);
        Assert.Equal(before.OwnerType, change.OwnerType);
        Assert.Equal(before.OwnerId, change.OwnerId);
        SameKey(before.StorageKey, change.OldStorageKey);
        SameKey(committed.StorageKey, change.NewStorageKey);
        Assert.Equal(committed.Visibility, change.Visibility);
        if (change.Visibility == Visibility.Public)
            SameKey(provider?.BuildPublicUrl(committed.StorageKey) ?? "/files/" + committed.StorageKey, change.NewPublicUrl);
        else
            Assert.Null(change.NewPublicUrl);
        return change;
    }

    internal static void AssertAdvanced(FileAsset before, FileAsset committed)
    {
        Assert.Equal(before.Id, committed.Id);
        Assert.Equal(before.OriginalFileName, committed.OriginalFileName);
        Assert.Equal(before.SizeBytes, committed.SizeBytes);
        Assert.NotNull(committed.UpdatedAtUtc);
        Assert.True(committed.UpdatedAtUtc > before.UpdatedAtUtc.GetValueOrDefault());
    }

    internal void AssertIdle()
    {
        Assert.Empty(Storage.Calls);
        Assert.Empty(Writer.Attempts);
    }

    public void Dispose()
    {
        _connection.Dispose();
        Assert.DoesNotContain("unexpected", Storage.Calls);
    }

    internal sealed class Host : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "Files.Tests";
        public string EnvironmentName { get; set; } = "Testing";
        public string ContentRootPath { get; set; } = string.Empty;
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }

    internal sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Origin { get; } = DateTimeOffset.UtcNow;
        public TimeSpan Offset { get; set; } = TimeSpan.FromHours(1);
        public override DateTimeOffset GetUtcNow() => Origin + Offset;
    }

    internal sealed class Capture : ILogger<FileStorageRelocator>
    {
        internal List<int> Events { get; } = [];
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Events.Add(eventId.Id);
    }

    internal sealed class Outbox : IOutboxWriter
    {
        internal List<FileStorageKeyChangedIntegrationEvent> Attempts { get; } = [];
        public Task AddAsync(IIntegrationEvent @event, CancellationToken ct = default)
        {
            Attempts.Add(Assert.IsType<FileStorageKeyChangedIntegrationEvent>(@event));
            return Task.CompletedTask;
        }
    }

    internal sealed class Store : IStorageService, IUploadSnapshotStore, IUploadRetirementStore, IFileScanner
    {
        public Task<string> UploadAsync<T>(FileUploadRequest request, FileType fileType,
            CancellationToken cancellationToken = default) where T : class => throw Unexpected();
        public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default) =>
            throw Unexpected();
        public Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default) =>
            throw Unexpected();
        public Task RemoveAsync(string path, CancellationToken cancellationToken = default) => throw Unexpected();
        public Task CopyAsync(string sourceKey, string destinationKey, CancellationToken cancellationToken = default) =>
            throw Unexpected();
        public Task<PresignedUploadUrl> GenerateUploadUrlAsync(string storageKey, string contentType, long maxBytes,
            TimeSpan ttl, CancellationToken cancellationToken = default) => throw Unexpected();
        public Task<Uri> GenerateDownloadUrlAsync(string storageKey, TimeSpan ttl, string? responseContentDisposition = null,
            CancellationToken cancellationToken = default) => throw Unexpected();

        private InvalidOperationException Unexpected()
        {
            Calls.Add("unexpected");
            return new InvalidOperationException("Unexpected unprivileged storage call.");
        }

        internal List<string> Calls { get; } = [];
        internal Dictionary<string, byte[]> Objects { get; } = new(StringComparer.Ordinal);
        internal Func<string, string> Url { get; set; } = key => "/files/" + key;
        internal List<string> Creates { get; } = [];
        internal List<string> Scans { get; } = [];
        internal List<string> Discards { get; } = [];
        internal List<string> Retirements { get; } = [];
        internal List<string> Heads { get; } = [];
        internal Func<string, Task>? AfterCreate { get; set; }
        internal Func<string, bool>? RefuseCreation { get; set; }
        internal Action<string>? BeforeHead { get; set; }
        internal string? ReportedProof { get; set; }
        internal Exception? DiscardFailure { get; set; }
        internal Exception? ScanFailure { get; set; }
        internal bool KeepSnapshot { get; set; }
        internal bool RefuseRetirement { get; set; }
        internal bool KeepRetiredObject { get; set; }
        internal ScanStatus Verdict { get; set; } = ScanStatus.Clean;

        internal void HasBytes(string key, byte[]? bytes = null)
        {
            Assert.True(Objects.TryGetValue(key, out var actual), "Expected an object at the designated key.");
            Assert.True(actual.AsSpan().SequenceEqual(bytes ?? Body), "Unexpected object bytes.");
        }

        internal void Absent(string key) =>
            Assert.False(Objects.ContainsKey(key), "An object was retained unexpectedly.");

        public string BuildPublicUrl(string storageKey)
        {
            Calls.Add("url");
            return Url(storageKey);
        }

        public Task<StoredObjectMetadata?> HeadObjectAsync(string storageKey, CancellationToken cancellationToken = default)
        {
            Calls.Add("head");
            Heads.Add(storageKey);
            BeforeHead?.Invoke(storageKey);
            if (storageKey == ReportedProof)
                return Task.FromResult<StoredObjectMetadata?>(new StoredObjectMetadata(96, "application/json",
                    DateTimeOffset.UtcNow, null));
            return Task.FromResult(Objects.TryGetValue(storageKey, out var bytes)
                ? new StoredObjectMetadata(bytes.Length, MediaType, DateTimeOffset.UtcNow, null) : null);
        }

        public Task<FileDownloadResponse?> DownloadAsync(string path, CancellationToken cancellationToken = default)
        {
            Calls.Add("get");
            return Task.FromResult(Objects.TryGetValue(path, out var bytes)
                ? new FileDownloadResponse
                {
                    Stream = new MemoryStream(bytes, writable: false),
                    FileName = Path.GetFileName(path),
                    ContentType = MediaType,
                    ContentLength = bytes.Length
                } : null);
        }

        public async Task<bool> TryCreateAsync(string destinationKey, Stream content, long sizeBytes,
            string contentType, CancellationToken cancellationToken)
        {
            Calls.Add("create");
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy, cancellationToken).ConfigureAwait(false);
            Creates.Add(destinationKey);
            Assert.Equal(sizeBytes, copy.Length);
            Assert.Equal(MediaType, contentType);
            if (RefuseCreation?.Invoke(destinationKey) == true || !Objects.TryAdd(destinationKey, copy.ToArray()))
                return false;
            if (AfterCreate is not null)
                await AfterCreate(destinationKey).ConfigureAwait(false);
            return true;
        }

        public Task RemoveStagingAsync(string stagingKey, CancellationToken cancellationToken)
        {
            Calls.Add("discard");
            Discards.Add(stagingKey);
            if (DiscardFailure is not null)
                throw DiscardFailure;
            if (!KeepSnapshot)
                Objects.Remove(stagingKey);
            return Task.CompletedTask;
        }

        public Task<bool> TryRetireAsync(string key, long sizeBytes, ReadOnlyMemory<byte> sha256,
            CancellationToken cancellationToken)
        {
            Calls.Add("retire");
            Retirements.Add(key);
            if (RefuseRetirement || !Objects.TryGetValue(key, out var bytes) || sizeBytes != bytes.Length
                || !sha256.Span.SequenceEqual(SHA256.HashData(bytes)))
                return Task.FromResult(false);
            return Task.FromResult(KeepRetiredObject || Objects.Remove(key));
        }

        public ValueTask<ScanStatus> ScanAsync(string storageKey, CancellationToken cancellationToken = default)
        {
            Calls.Add("scan");
            Scans.Add(storageKey);
            return ScanFailure is null ? ValueTask.FromResult(Verdict) : ValueTask.FromException<ScanStatus>(ScanFailure);
        }
    }
}
