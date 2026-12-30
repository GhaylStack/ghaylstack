using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Xunit;

namespace Files.Tests.Services;

public sealed class FileStorageRelocatorGuardTests : IDisposable
{
    private const string Tenant = "acme";
    private const string FilePart = "7a46d18f87d64e96bcbbce422ccc928c";
    private const string Suffix = $"{FilePart}/manual.pdf";
    private const string HistoricalKey = $"tenants/acme/myfiles/2026/08/{Suffix}";
    private static readonly Guid FileId = Guid.ParseExact(FilePart, "N");
    private static readonly Guid OperationId = Guid.Parse("ed4685ad-26bf-4ae3-9d53-e3017de5969b");
    private static readonly DateTimeOffset MovedAt = new(2026, 8, 5, 11, 42, 0, TimeSpan.Zero);
    private static readonly string CurrentKey = StorageKeyBuilder.Build(
        Tenant, "MyFiles", FileId, "manual.pdf", MovedAt, Visibility.Private);
    private static readonly NullLogger<FileStorageRelocator> Logger = NullLogger<FileStorageRelocator>.Instance;

    private readonly IStorageService _storage = Substitute.For<IStorageService>();
    private readonly IOutboxWriter _outbox = Substitute.For<IOutboxWriter>();
    private readonly IUploadSnapshotStore _snapshots = Substitute.For<IUploadSnapshotStore>();
    private readonly IUploadRetirementStore _retirement = Substitute.For<IUploadRetirementStore>();
    private readonly IFileScanner _scanner = Substitute.For<IFileScanner>();
    private readonly FilesDbContext _db = new(
        SelectTenant(Tenant),
        new DbContextOptionsBuilder<FilesDbContext>().Options,
        Options.Create(new DatabaseOptions()),
        Substitute.For<IHostEnvironment>());

    [Fact]
    public void Constructor_requires_only_the_five_core_dependencies()
    {
        var tenant = SelectTenant(Tenant);
        _ = new FileStorageRelocator(_db, _storage, _outbox, tenant, Logger);

        Assert.Throws<ArgumentNullException>("db",
            () => new FileStorageRelocator(null!, _storage, _outbox, tenant, Logger));
        Assert.Throws<ArgumentNullException>("storage",
            () => new FileStorageRelocator(_db, null!, _outbox, tenant, Logger));
        Assert.Throws<ArgumentNullException>("outbox",
            () => new FileStorageRelocator(_db, _storage, null!, tenant, Logger));
        Assert.Throws<ArgumentNullException>("tenantAccessor",
            () => new FileStorageRelocator(_db, _storage, _outbox, null!, Logger));
        Assert.Throws<ArgumentNullException>("logger",
            () => new FileStorageRelocator(_db, _storage, _outbox, tenant, null!));
        AssertNoExternalCalls();
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(Tenant, false)]
    [InlineData("  ", true)]
    [InlineData("contoso", true)]
    [InlineData("ACME", true)]
    public async Task Invalid_selection_hides_the_file_and_denies_both_cleanup_operations(string? selectedId, bool active)
    {
        var service = CreateService(selectedId, active);
        var token = TestContext.Current.CancellationToken;
        var invoked = false;

        var result = await service.ApplyAsync(FileId, _ => invoked = true, token);

        Assert.Null(result);
        Assert.False(invoked);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.DeleteIfUnreferencedAsync(FileId, CurrentKey, token));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.RetireHistoricalAsync(Change(), token));
        AssertNoExternalCalls();
    }

    [Fact]
    public async Task Null_mutation_is_rejected_before_cancellation_and_tenant_selection()
    {
        var service = CreateService(null);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await caller.CancelAsync();

        await Assert.ThrowsAsync<ArgumentNullException>("mutate",
            () => service.ApplyAsync(FileId, null!, caller.Token));
        AssertNoExternalCalls();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public async Task Invalid_key_is_rejected_before_cancellation_and_tenant_selection(string? key)
    {
        var service = CreateService(null);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await caller.CancelAsync();

        Task Delete() => service.DeleteIfUnreferencedAsync(FileId, key!, caller.Token);
        if (key is null)
        {
            await Assert.ThrowsAsync<ArgumentNullException>("storageKey", Delete);
        }
        else
        {
            await Assert.ThrowsAsync<ArgumentException>("storageKey", Delete);
        }

        AssertNoExternalCalls();
    }

    [Theory]
    [InlineData(Tenant)]
    [InlineData(null)]
    public async Task Cancellation_preserves_the_supplied_token_before_tenant_checks(string? selectedId)
    {
        var service = CreateService(selectedId);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        await caller.CancelAsync();
        var token = caller.Token;
        var invoked = false;

        var apply = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.ApplyAsync(FileId, _ => invoked = true, token));
        var delete = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.DeleteIfUnreferencedAsync(FileId, CurrentKey, token));
        var retire = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.RetireHistoricalAsync(Change(), token));

        Assert.Equal(token, apply.CancellationToken);
        Assert.Equal(token, delete.CancellationToken);
        Assert.Equal(token, retire.CancellationToken);
        Assert.False(invoked);
        AssertNoExternalCalls();
    }

    [Theory]
    [InlineData($"private/tenants/contoso/myfiles/2026/08/{Suffix}")]
    [InlineData($"staging/{HistoricalKey}")]
    [InlineData($"private/tenants/acme/myfiles/2026/13/{Suffix}")]
    [InlineData($"private/tenants/acme/unknown/2026/08/{Suffix}")]
    [InlineData("private/tenants/acme/myfiles/2026/08/00000000000000000000000000000000/manual.pdf")]
    [InlineData("private/tenants/acme/myfiles/2026/08/7a46d18f-87d6-4e96-bcbb-ce422ccc928c/manual.pdf")]
    public async Task Delete_requires_a_canonical_asset_path_for_the_selected_tenant(string key)
    {
        var service = CreateService();

        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.DeleteIfUnreferencedAsync(FileId, key, TestContext.Current.CancellationToken));
        AssertNoExternalCalls();
    }

    [Theory]
    [InlineData("foreign tenant")]
    [InlineData("missing tenant")]
    [InlineData("tenant casing")]
    [InlineData("empty operation")]
    [InlineData("file as operation")]
    [InlineData("foreign source")]
    [InlineData("source casing")]
    [InlineData("different file")]
    [InlineData("missing timestamp")]
    [InlineData("blank correlation")]
    public async Task Historical_retirement_requires_a_matching_event_identity(string defect)
    {
        var change = defect switch
        {
            "foreign tenant" => Change() with { TenantId = "contoso" },
            "missing tenant" => Change() with { TenantId = null },
            "tenant casing" => Change() with { TenantId = "ACME" },
            "empty operation" => Change() with { Id = Guid.Empty },
            "file as operation" => Change() with { Id = FileId },
            "foreign source" => Change() with { Source = "Catalog" },
            "source casing" => Change() with { Source = "files" },
            "different file" => Change() with { FileAssetId = Guid.Parse("63893ee3-1b56-4a97-ae28-4e6bf1a94a4c") },
            "missing timestamp" => Change() with { OccurredOnUtc = default },
            "blank correlation" => Change() with { CorrelationId = "  " },
            _ => throw new ArgumentOutOfRangeException(nameof(defect))
        };

        await AssertRetirementDeniedAsync(change);
    }

    [Theory]
    [InlineData($"public/{HistoricalKey}")]
    [InlineData($"private/tenants/acme/myfiles/2026/07/{Suffix}")]
    [InlineData($"tenants/contoso/myfiles/2026/08/{Suffix}")]
    [InlineData("tenants/acme/myfiles/2026/08/63893ee31b564a97ae284e6bf1a94a4c/manual.pdf")]
    [InlineData("tenants/acme/myfiles/2026/08/invalid/manual.pdf")]
    public async Task Historical_retirement_rejects_current_foreign_and_malformed_old_keys(string oldKey)
    {
        await AssertRetirementDeniedAsync(Change() with { OldStorageKey = oldKey });
    }

    public void Dispose() => _db.Dispose();

    private static IMultiTenantContextAccessor<AppTenantInfo> SelectTenant(string? id, bool active = true)
    {
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        var tenant = id is null ? null : new AppTenantInfo(id, Tenant) { IsActive = active, ConnectionString = "" };
        accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(tenant));
        return accessor;
    }

    private FileStorageRelocator CreateService(string? selectedId = Tenant, bool active = true) =>
        new(_db, _storage, _outbox, SelectTenant(selectedId, active), Logger, _snapshots, _retirement, scanner: _scanner);

    private static FileStorageKeyChangedIntegrationEvent Change() =>
        new(OperationId, MovedAt.UtcDateTime, Tenant, "relocation-guard", "Files", FileId,
            "MyFiles", null, HistoricalKey, CurrentKey, Visibility.Private);

    private async Task AssertRetirementDeniedAsync(FileStorageKeyChangedIntegrationEvent change)
    {
        var service = CreateService();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(
            () => service.RetireHistoricalAsync(change, TestContext.Current.CancellationToken)).ConfigureAwait(true);
        AssertNoExternalCalls();
    }

    private void AssertNoExternalCalls()
    {
        Assert.Empty(_storage.ReceivedCalls());
        Assert.Empty(_outbox.ReceivedCalls());
        Assert.Empty(_snapshots.ReceivedCalls());
        Assert.Empty(_retirement.ReceivedCalls());
        Assert.Empty(_scanner.ReceivedCalls());
    }
}
