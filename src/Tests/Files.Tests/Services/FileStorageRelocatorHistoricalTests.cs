using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Local;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Framework.Storage;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;
using static Files.Tests.Services.RelocationFixture;

namespace Files.Tests.Services;

public sealed class FileStorageRelocatorHistoricalTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task H1_ReferencedHistoricalKeyIsNeverTouched(bool deleted)
    {
        using var f = new RelocationFixture();
        await f.InitializeAsync();
        var change = HistoricalEvent(f);
        var before = await f.SeedAsync(key: change.OldStorageKey, deleted: deleted);
        f.Storage.Objects.Add(change.OldStorageKey, Body);
        await using var db = f.Open();

        await f.Create(db).RetireHistoricalAsync(change, Token);

        f.AssertIdle();
        f.Storage.HasBytes(change.OldStorageKey);
        if (deleted)
            Assert.Null(await f.ReadAsync());
        else
            SameRow(before, await f.ReadAsync());
    }

    private static FileStorageKeyChangedIntegrationEvent HistoricalEvent(RelocationFixture f) =>
        new(Guid.NewGuid(), f.Clock.GetUtcNow().UtcDateTime, Tenant, Guid.NewGuid().ToString("N"), "Files",
            f.Id, "MyFiles", null, f.HistoricalKey,
            f.NewKey, Visibility.Public, "/files/" + f.NewKey);

    [Theory]
    [InlineData("present")]
    [InlineData("absent")]
    [InlineData("unavailable")]
    public async Task H2_WithoutProofOnlyConfirmedAbsenceCompletesSilently(string observation)
    {
        using var f = new RelocationFixture();
        var current = await f.PrepareAsync(visibility: Visibility.Public);
        var change = HistoricalEvent(f);
        if (observation != "absent")
            f.Storage.Objects.Add(f.HistoricalKey, Body);
        var sentinel = new IOException("Cannot confirm absence.");
        if (observation == "unavailable")
            f.Storage.BeforeHead = key =>
            {
                if (key == f.HistoricalKey)
                    throw sentinel;
            };
        await using var db = f.Open();

        var error = await Record.ExceptionAsync(() => f.Create(db).RetireHistoricalAsync(change, Token));

        if (observation == "unavailable")
        {
            Assert.Same(sentinel, error);
            f.Storage.BeforeHead = null;
            await f.Create(db).RetireHistoricalAsync(change, Token);
            Assert.Contains(1826, f.Logger.Events);
        }
        else
            Assert.Null(error);
        if (observation == "present")
            Assert.Contains(1826, f.Logger.Events);
        else if (observation == "absent")
            Assert.DoesNotContain(1826, f.Logger.Events);
        if (observation == "absent")
            f.Storage.Absent(f.HistoricalKey);
        else
            f.Storage.HasBytes(f.HistoricalKey);
        f.Storage.HasBytes(f.NewKey);
        SameRow(current, await f.ReadAsync());
        Assert.Empty(f.Storage.Creates);
        Assert.Empty(f.Storage.Retirements);
        Assert.Empty(f.Storage.Discards);
        Assert.Empty(f.Writer.Attempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task H3_ReportedProofIsInsufficientWithoutEnrollmentOrMatchingSuccessor(bool mismatch)
    {
        using var f = new RelocationFixture();
        var current = await f.PrepareAsync(visibility: mismatch ? Visibility.Private : Visibility.Public);
        var change = HistoricalEvent(f);
        f.Storage.Objects.Add(f.HistoricalKey, Body);
        f.Storage.ReportedProof = $"staging/tenants/{Tenant}/retirements/{f.Id:N}/{change.Id:N}/proof.json";
        await using var db = f.Open();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            f.Create(db, historical: mismatch).RetireHistoricalAsync(change, Token));

        Assert.True(f.Storage.Heads.Exists(key => key == f.Storage.ReportedProof), "Expected proof metadata lookup.");
        SameRow(current, await f.ReadAsync());
        f.Storage.HasBytes(f.HistoricalKey);
        f.Storage.HasBytes(current.StorageKey);
        Assert.Empty(f.Storage.Retirements);
        Assert.Empty(f.Storage.Discards);
        Assert.Empty(f.Storage.Creates);
        Assert.Empty(f.Writer.Attempts);
    }

    [Fact]
    public Task H4_HistoricalGenerationRetiresOnlyAfterDrainAndReplayIsSafe() =>
        ExerciseLocalProviderAsync("control");

    [Theory]
    [InlineData("correlation")]
    [InlineData("successor")]
    [InlineData("metadata")]
    [InlineData("shape")]
    public Task H5_ChangedEvidencePreservesPriorGenerationAndProof(string scenario) =>
        ExerciseLocalProviderAsync(scenario);

    private static async Task ExerciseLocalProviderAsync(string scenario)
    {
        using var f = new RelocationFixture();
        await f.InitializeAsync().ConfigureAwait(false);
        var before = await f.SeedAsync(key: f.HistoricalKey).ConfigureAwait(false);
        using var volume = new LocalVolume();
        await File.WriteAllBytesAsync(volume.SeedPath(f.HistoricalKey), Body, Token).ConfigureAwait(false);

        var host = new Host { ContentRootPath = volume.Root, WebRootPath = volume.Root };
        var selection = Accessor(Tenant);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IWebHostEnvironment>(host);
        services.AddSingleton<IMultiTenantContextAccessor<AppTenantInfo>>(selection);
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddGhaylLocalFileStorage();
        services.Configure<LocalRetirementOptions>(options => options.ExclusiveManagedWriters = true);
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var storage = scope.ServiceProvider.GetRequiredService<IStorageService>();
        var snapshots = scope.ServiceProvider.GetRequiredService<IUploadSnapshotStore>();
        var retirement = scope.ServiceProvider.GetRequiredService<IUploadRetirementStore>();
        Assert.Same(snapshots, retirement);
        var settings = f.Settings(historical: true);
        using var db = f.Open();
        var mover = new FileStorageRelocator(db, storage, f.Writer, selection, f.Logger,
            snapshots, retirement, Options.Create(settings), f.Storage, host, f.Clock);

        var moved = await mover.ApplyAsync(f.Id, Publish, Token).ConfigureAwait(false);

        var committed = Assert.IsType<FileAsset>(await f.ReadAsync().ConfigureAwait(false));
        SameRow(committed, moved);
        AssertAdvanced(before, committed);
        Assert.Equal(Visibility.Public, committed.Visibility);
        var change = f.AssertEvent(before, committed, storage);
        var proof = $"staging/tenants/{Tenant}/retirements/{f.Id:N}/{change.Id:N}/proof.json";
        var initialProof = await storage.HeadObjectAsync(proof, Token).ConfigureAwait(false);
        Assert.NotNull(initialProof);
        Assert.InRange(initialProof.SizeBytes, 1, 512);
        Assert.Equal("application/json", initialProof.ContentType, ignoreCase: true);
        var proofPath = volume.PathFor(proof);
        var enrolled = await File.ReadAllBytesAsync(proofPath, Token).ConfigureAwait(false);
        await AssertBytesAsync(storage, change.OldStorageKey).ConfigureAwait(false);
        await AssertBytesAsync(storage, change.NewStorageKey).ConfigureAwait(false);

        var deadline = settings.EnforcedSinceUtc!.Value + settings.MaximumGrantLifetime!.Value
            + settings.MaximumRequestDuration!.Value + settings.ClockSkewAllowance!.Value;
        f.Clock.Offset = deadline - f.Clock.Origin;
        await Assert.ThrowsAsync<InvalidOperationException>(() => mover.RetireHistoricalAsync(change, Token))
            .ConfigureAwait(false);
        await AssertProofAsync(proofPath, enrolled).ConfigureAwait(false);
        await AssertBytesAsync(storage, change.OldStorageKey).ConfigureAwait(false);

        f.Clock.Offset += TimeSpan.FromTicks(1);
        if (scenario == "control")
        {
            await mover.RetireHistoricalAsync(change, Token).ConfigureAwait(false);
            Assert.Null(await storage.HeadObjectAsync(proof, Token).ConfigureAwait(false));
            Assert.Null(await storage.HeadObjectAsync(change.OldStorageKey, Token).ConfigureAwait(false));
            await mover.RetireHistoricalAsync(change, Token).ConfigureAwait(false);
        }
        else
        {
            if (scenario == "correlation")
                change = change with { CorrelationId = Guid.NewGuid().ToString("N") };
            else if (scenario == "successor")
                await volume.ReplaceAsync(change.NewStorageKey, Body).ConfigureAwait(false);
            else if (scenario == "metadata")
                await volume.ReplaceAsync(proof, []).ConfigureAwait(false);
            else
                await volume.ReplaceAsync(proof, "[]"u8.ToArray()).ConfigureAwait(false);

            var priorEvidence = await File.ReadAllBytesAsync(proofPath, Token).ConfigureAwait(false);
            await Assert.ThrowsAsync<InvalidOperationException>(() => mover.RetireHistoricalAsync(change, Token))
                .ConfigureAwait(false);
            await AssertBytesAsync(storage, change.OldStorageKey).ConfigureAwait(false);
            await AssertProofAsync(proofPath, priorEvidence).ConfigureAwait(false);
        }

        SameRow(committed, await f.ReadAsync().ConfigureAwait(false));
        await AssertBytesAsync(storage, change.NewStorageKey).ConfigureAwait(false);
        Assert.Single(f.Writer.Attempts);
    }

    private static async Task AssertProofAsync(string proofPath, byte[] expected)
    {
        Assert.True(File.Exists(proofPath), "Historical evidence was discarded.");
        var observed = await File.ReadAllBytesAsync(proofPath, Token).ConfigureAwait(false);
        Assert.True(observed.AsSpan().SequenceEqual(expected), "Historical evidence was rewritten.");
    }

    private static async Task AssertBytesAsync(IStorageService storage, string key)
    {
        var response = await storage.DownloadAsync(key, Token).ConfigureAwait(false);
        Assert.NotNull(response);
        using var stream = response.Stream;
        using var bytes = new MemoryStream();
        await stream.CopyToAsync(bytes, Token).ConfigureAwait(false);
        Assert.True(bytes.ToArray().AsSpan().SequenceEqual(Body), "Unexpected local object bytes.");
    }

    private sealed class LocalVolume : IDisposable
    {
        private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("relocation-");
        internal string Root => _directory.FullName;

        internal string PathFor(string key)
        {
            var path = Path.GetFullPath(key, Root);
            if (!path.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new InvalidOperationException("Unexpected path outside the isolated test directory.");
            return path;
        }

        internal string SeedPath(string key)
        {
            Assert.Empty(_directory.EnumerateFileSystemInfos());
            var path = PathFor(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            return path;
        }

        internal async Task ReplaceAsync(string key, byte[] bytes)
        {
            var path = PathFor(key);
            Assert.True(File.Exists(path), "The fixture must own the generated file before replacement.");
            var replacement = PathFor(Guid.NewGuid().ToString("N"));
            await File.WriteAllBytesAsync(replacement, bytes, Token).ConfigureAwait(false);
            File.Move(replacement, path, overwrite: true);
        }

        public void Dispose()
        {
            Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), _directory.Parent?.FullName);
            Assert.False(_directory.Attributes.HasFlag(FileAttributes.ReparsePoint));
            _directory.Delete(recursive: true);
        }
    }
}
