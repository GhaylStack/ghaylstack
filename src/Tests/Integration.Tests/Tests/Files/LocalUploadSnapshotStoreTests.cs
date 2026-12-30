using System.Security.Cryptography;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Local;
using GhaylStack.Framework.Storage.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

namespace Integration.Tests.Tests.Files;

/// <summary>Real local provider and file locks, isolated from the API host and external services.</summary>
public sealed class LocalUploadSnapshotStoreTests : IDisposable
{
    private const string Id = "11111111111111111111111111111111";
    private const string Move = "22222222222222222222222222222222";
    private const string Legacy = $"tenants/alpha/myfiles/2026/03/{Id}/manual.pdf";
    private const string Final = "private/" + Legacy;
    private const string Snapshot = $"staging/tenants/alpha/snapshots/{Id}/{Move}/manual.pdf";
    private const string Receipt = $"staging/tenants/alpha/snapshots/{Id}/{Id}/receipt.json";
    private const string Proof = $"staging/tenants/alpha/retirements/{Id}/{Move}/proof.json";
    private const string Pdf = "application/pdf";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("local-snapshot-");
    private readonly TenantSelection _tenant = new();
    private readonly LocalStorageService _storage;
    private readonly LocalUploadSnapshotStore _store;
    private static CancellationToken Stop => TestContext.Current.CancellationToken;
    private IHistoricalRetirementStore History => _store;

    public LocalUploadSnapshotStoreTests()
    {
        _storage = new LocalStorageService(new LocalEnvironment(_root.FullName)) { TenantContext = _tenant };
        _store = new LocalUploadSnapshotStore(_storage,
            Options.Create(new LocalRetirementOptions { ExclusiveManagedWriters = true }));
    }

    [Theory]
    [InlineData(Snapshot, Pdf)]
    [InlineData(Receipt, "application/json")]
    [InlineData(Final, Pdf)]
    [InlineData("public/" + Legacy, "APPLICATION/PDF")]
    public async Task OnlyTheFirstPublicationOwnsTheObject(string key, string media)
    {
        var bytes = Enumerable.Range(0, 131077).Select(i => (byte)(i % 251)).ToArray();
        using var original = new MemoryStream(bytes, writable: false);
        Assert.True(await _store.TryCreateAsync(key, original, bytes.Length, media, Stop));
        Assert.True(original.CanRead);
        using var retry = new MemoryStream([6, 4, 2]);
        Assert.False(await _store.TryCreateAsync(key, retry, 3, media, Stop));
        Assert.Equal(0, retry.Position);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Location(key), Stop));
        Assert.Equal(bytes.Length, await _storage.GetSizeAsync(key, Stop));
        AssertNoTemporaryFiles();
    }

    [Fact]
    public async Task ConcurrentPublicationKeepsTheWinnerAndCleansOnlyTheLosingCopy()
    {
        using var winner = new MemoryStream([7, 5, 3]);
        using var late = new InterleavedRead(async () =>
        {
            Assert.False(File.Exists(Location(Final)));
            Assert.True(await _store.TryCreateAsync(Final, winner, 3, Pdf, Stop));
        });
        Assert.False(await _store.TryCreateAsync(Final, late, late.Length, Pdf, Stop));
        Assert.Equal(winner.ToArray(), await File.ReadAllBytesAsync(Location(Final), Stop));
        AssertNoTemporaryFiles();
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(5, 6)]
    [InlineData(65537, 65536)]
    public async Task InexactStreamRollsBackAndAllowsFreshPublication(int actual, int declared)
    {
        using var source = new MemoryStream(new byte[actual], writable: false);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _store.TryCreateAsync(Snapshot, source, declared, Pdf, Stop));
        Assert.True(source.CanRead);
        Assert.False(File.Exists(Location(Snapshot)));
        AssertNoTemporaryFiles();
        using var retry = new MemoryStream([1]);
        Assert.True(await _store.TryCreateAsync(Snapshot, retry, 1, Pdf, Stop));
        Assert.Equal(retry.ToArray(), await File.ReadAllBytesAsync(Location(Snapshot), Stop));
    }

    [Fact]
    public async Task UnreadableOrInvalidInputCannotCreateAnObject()
    {
        using var body = new MemoryStream([1]);
        await Assert.ThrowsAsync<ArgumentNullException>(() => _store.TryCreateAsync(Final, null!, 1, Pdf, Stop));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _store.TryCreateAsync(Final, body, 0, Pdf, Stop));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.TryCreateAsync(Final, body, 1, "image/png", Stop));
        Assert.Equal(0, body.Position);
        await body.DisposeAsync();
        await Assert.ThrowsAsync<InvalidDataException>(() => _store.TryCreateAsync(Final, body, 1, Pdf, Stop));
        Assert.Empty(_root.EnumerateFileSystemInfos());
    }

    [Fact]
    public async Task CancellationDuringCopyRollsBackAndPreservesTheCallersStream()
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(Stop);
        using var source = new InterleavedRead(cancellation.CancelAsync);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _store.TryCreateAsync(Snapshot, source, source.Length, Pdf, cancellation.Token));
        Assert.True(source.CanRead);
        Assert.False(File.Exists(Location(Snapshot)));
        AssertNoTemporaryFiles();
    }

    [Fact]
    public async Task TenantDriftBeforePublicationLeavesNoPartialObject()
    {
        using var source = new InterleavedRead(() =>
        {
            _tenant.Select("beta");
            return Task.CompletedTask;
        });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _store.TryCreateAsync(Snapshot, source, source.Length, Pdf, Stop));
        Assert.False(File.Exists(Location(Snapshot)));
        AssertNoTemporaryFiles();
    }

    [Theory]
    [InlineData(Legacy)]
    [InlineData(Proof)]
    [InlineData("private/tenants/beta/myfiles/2026/03/" + Id + "/manual.pdf")]
    [InlineData("staging/tenants/alpha/snapshots/" + Id + "/" + Id + "/manual.pdf")]
    public async Task OrdinaryMutationCannotClaimOrRemoveForeignOrReservedKeys(string key)
    {
        using var source = new MemoryStream([9]);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _store.TryCreateAsync(key, source, 1, Pdf, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _store.RemoveStagingAsync(key, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _store.TryRetireAsync(key, 1, SHA256.HashData(source.ToArray()), Stop));
        Assert.Equal(0, source.Position);
        Assert.Empty(_root.EnumerateFileSystemInfos());
    }

    [Fact]
    public async Task CleanupRechecksTenantAndOnlyDiscardsOwnedStaging()
    {
        using var body = new MemoryStream([1, 2]);
        Assert.True(await _store.TryCreateAsync(Snapshot, body, 2, Pdf, Stop));
        var target = _storage.Paths.Resolve(Snapshot, "alpha")!;
        Task cleanup;
        using (await LocalObjectFence.EnterAsync(_storage.Paths, target, Stop))
        {
            cleanup = _store.RemoveStagingAsync(Snapshot, Stop);
            Assert.False(cleanup.IsCompleted);
            _tenant.Select("beta");
        }

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => cleanup);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _storage.DownloadAsync(Snapshot, Stop));
        Assert.Equal(body.ToArray(), await File.ReadAllBytesAsync(Location(Snapshot), Stop));
        _tenant.Select("alpha");
        await Assert.ThrowsAsync<InvalidOperationException>(() => _storage.RemoveAsync(Snapshot, Stop));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _storage.CopyAsync(Snapshot, Final, Stop));
        await _store.RemoveStagingAsync(Snapshot, Stop);
        await _store.RemoveStagingAsync(Snapshot, Stop);
        Assert.False(File.Exists(Location(Snapshot)));
        Assert.False(File.Exists(Location(Final)));
    }

    [Fact]
    public async Task RetirementRequiresTheExactDigestAndLengthAndReplaysAbsence()
    {
        var bytes = Enumerable.Range(0, 196619).Select(i => (byte)(i % 251)).ToArray();
        using var content = new MemoryStream(bytes, writable: false);
        Assert.True(await _store.TryCreateAsync(Final, content, bytes.Length, Pdf, Stop));
        var digest = SHA256.HashData(bytes);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            _store.TryRetireAsync(Final, bytes.Length, digest.AsMemory(1), Stop));
        Assert.False(await _store.TryRetireAsync(Final, bytes.Length - 1, digest, Stop));
        Assert.False(await _store.TryRetireAsync(Final, bytes.Length, SHA256.HashData("different"u8), Stop));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Location(Final), Stop));
        Assert.True(await _store.TryRetireAsync(Final, bytes.Length, digest, Stop));
        Assert.False(File.Exists(Location(Final)));
        Assert.True(await _store.TryRetireAsync(Final, bytes.Length, digest, Stop));
    }

    [Fact]
    public async Task RetirementFreezesTheCallersDigestWhileWaitingForAnotherWriter()
    {
        byte[] data = [4, 8, 15, 16, 23, 42];
        await SeedAsync(Final, data);
        var digest = SHA256.HashData("stale"u8);
        var target = _storage.Paths.Resolve(Final, "alpha")!;
        Task<bool> pending;
        using (await LocalObjectFence.EnterAsync(_storage.Paths, target, Stop))
        {
            pending = _store.TryRetireAsync(Final, data.Length, digest, Stop);
            Assert.False(pending.IsCompleted);
            SHA256.HashData(data, digest);
        }

        Assert.False(await pending);
        Assert.Equal(data, await File.ReadAllBytesAsync(Location(Final), Stop));
    }

    [Fact]
    public async Task RetirementCannotDeleteWhenTheTenantChangedUnderContention()
    {
        byte[] data = [1, 4, 9];
        await SeedAsync(Final, data);
        var target = _storage.Paths.Resolve(Final, "alpha")!;
        Task<bool> pending;
        using (await LocalObjectFence.EnterAsync(_storage.Paths, target, Stop))
        {
            pending = _store.TryRetireAsync(Final, data.Length, SHA256.HashData(data), Stop);
            Assert.False(pending.IsCompleted);
            _tenant.Select("beta");
        }

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => pending);
        Assert.Equal(data, await File.ReadAllBytesAsync(Location(Final), Stop));
    }

    [Fact]
    public async Task ACompletedConcurrentRemovalIsAnIdempotentSuccess()
    {
        byte[] data = [1, 3, 5];
        await SeedAsync(Final, data);
        var target = _storage.Paths.Resolve(Final, "alpha")!;
        Task<bool> pending;
        using (await LocalObjectFence.EnterAsync(_storage.Paths, target, Stop))
        {
            pending = _store.TryRetireAsync(Final, data.Length, SHA256.HashData(data), Stop);
            Assert.False(pending.IsCompleted);
            File.Delete(Location(Final));
        }

        Assert.True(await pending);
        Assert.False(File.Exists(Location(Final)));
    }

    [Fact]
    public async Task HistoricalRetirementBindsTheGenerationToBothPathAndVersion()
    {
        byte[] bytes = [3, 1, 4, 1, 5];
        var digest = SHA256.HashData(bytes);
        await SeedAsync(Legacy, bytes);
        await SeedAsync(Final, bytes);
        var generation = Assert.IsType<string>(await History.GenerationAsync(Legacy, bytes.Length, Stop));
        var successor = Assert.IsType<string>(await History.SuccessorGenerationAsync(Final, bytes.Length, Stop));
        Assert.NotEqual(generation, successor);
        Assert.Null(await History.GenerationAsync(Legacy, bytes.Length + 1, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            History.TryRetireHistoricalAsync(Legacy, "unknown", bytes.Length, digest, Stop));
        Assert.False(await History.TryRetireHistoricalAsync(Legacy, successor, bytes.Length, digest, Stop));
        File.SetLastWriteTimeUtc(Location(Legacy), DateTime.UnixEpoch.AddDays(10000));
        var replacement = Assert.IsType<string>(await History.GenerationAsync(Legacy, bytes.Length, Stop));
        Assert.NotEqual(generation, replacement);
        Assert.False(await History.TryRetireHistoricalAsync(Legacy, generation, bytes.Length, digest, Stop));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Location(Legacy), Stop));
        Assert.True(await History.TryRetireHistoricalAsync(Legacy, replacement, bytes.Length, digest, Stop));
        Assert.Null(await History.GenerationAsync(Legacy, bytes.Length, Stop));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Location(Final), Stop));
        Assert.Equal(successor, await History.SuccessorGenerationAsync(Final, bytes.Length, Stop));
    }

    [Fact]
    public async Task HistoricalProofCanOnlyBeWrittenAndRemovedThroughItsDedicatedCapability()
    {
        byte[] proof = "[\"demo\",\"revision\"]"u8.ToArray();
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => History.TrySaveProofAsync(Proof, Array.Empty<byte>(), Stop));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => History.TrySaveProofAsync(Proof, new byte[513], Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => History.TrySaveProofAsync(Receipt, proof, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => History.DiscardProofAsync(Receipt, Stop));
        Assert.True(await History.TrySaveProofAsync(Proof, proof, Stop));
        Assert.False(await History.TrySaveProofAsync(Proof, "[]"u8.ToArray(), Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _store.RemoveStagingAsync(Proof, Stop));
        _tenant.Select("beta");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => History.DiscardProofAsync(Proof, Stop));
        Assert.Equal(proof, await File.ReadAllBytesAsync(Location(Proof), Stop));
        _tenant.Select("alpha");
        await History.DiscardProofAsync(Proof, Stop);
        await History.DiscardProofAsync(Proof, Stop);
        Assert.False(File.Exists(Location(Proof)));
        AssertNoTemporaryFiles();
    }

    [Fact]
    public async Task DefaultSettingsDoNotAttestOrRetireExistingBytes()
    {
        var ordinary = new LocalUploadSnapshotStore(_storage);
        IHistoricalRetirementStore historical = ordinary;
        byte[] payload = [2, 4, 8];
        await SeedAsync(Final, payload);
        await SeedAsync(Legacy, payload);
        Assert.Null(await historical.GenerationAsync(Legacy, payload.Length, Stop));
        await Assert.ThrowsAsync<InvalidOperationException>(() => historical.TrySaveProofAsync(Proof, payload, Stop));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ordinary.TryRetireAsync(Final, payload.Length, SHA256.HashData(payload), Stop));
        Assert.Equal(payload, await File.ReadAllBytesAsync(Location(Final), Stop));
        Assert.Equal(payload, await File.ReadAllBytesAsync(Location(Legacy), Stop));
        Assert.False(File.Exists(Location(Proof)));
    }

    [Fact]
    public async Task DirectoryCollisionsAreNeverReportedAsMissingObjects()
    {
        Directory.CreateDirectory(Location(Final));
        Directory.CreateDirectory(Location(Snapshot));
        Directory.CreateDirectory(Location(Legacy));
        using var data = new MemoryStream([3]);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _store.TryCreateAsync(Final, data, 1, Pdf, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _store.RemoveStagingAsync(Snapshot, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => History.GenerationAsync(Legacy, 1, Stop));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            _store.TryRetireAsync(Final, 1, SHA256.HashData(data.ToArray()), Stop));
        Assert.True(Directory.Exists(Location(Final)));
        Assert.True(Directory.Exists(Location(Snapshot)));
        Assert.True(Directory.Exists(Location(Legacy)));
    }

    private string Location(string key) => Path.Combine(_root.FullName, key);

    private async Task SeedAsync(string key, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Location(key))!);
        await File.WriteAllBytesAsync(Location(key), content, Stop);
    }

    private void AssertNoTemporaryFiles() =>
        Assert.Empty(_root.EnumerateFiles("*.tmp", SearchOption.AllDirectories));

    public void Dispose() => _root.Delete(recursive: true);

    private sealed class InterleavedRead(Func<Task> beforeRead) : MemoryStream([1, 2, 3], writable: false)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == 0)
            {
                await beforeRead();
            }

            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private sealed class TenantSelection : IMultiTenantContextAccessor<AppTenantInfo>
    {
        public IMultiTenantContext<AppTenantInfo> MultiTenantContext { get; private set; } = Context("alpha");
        IMultiTenantContext IMultiTenantContextAccessor.MultiTenantContext => MultiTenantContext;

        internal void Select(string id) => MultiTenantContext = Context(id);
        private static MultiTenantContext<AppTenantInfo> Context(string id) =>
            new(new AppTenantInfo(id, id) { IsActive = true, ValidUpto = DateTime.UtcNow.AddDays(1) });
    }

    private sealed class LocalEnvironment(string root) : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = nameof(LocalUploadSnapshotStoreTests);
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = root;
        public string WebRootPath { get; set; } = root;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
    }
}
