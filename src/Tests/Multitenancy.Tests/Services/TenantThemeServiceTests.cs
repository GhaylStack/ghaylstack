using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Caching;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.DTOs;
using GhaylStack.Framework.Storage.Local;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Multitenancy.Domain;
using GhaylStack.Modules.Multitenancy.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Multitenancy.Tests.Services;

public sealed class TenantThemeServiceTests : IAsyncLifetime
{
    private const string North = "north";
    private const string South = "south";
    private const string Logo = "public/uploads/tenanttheme/1ef146b90cfb4ddb890872f47ff705fb_mark.png";
    private const string Icon = "uploads/tenanttheme/9a4d867691af4a3ea486a45b7f8d0ed9_tab.ico";
    private const string Color = "#197860";
    private const int LogoLimit = 512 * 1024;
    private static readonly Guid Actor = new("8fe304ab-8cde-44a6-a7b9-a5a06db839f0");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private readonly IStorageService _objects = Substitute.For<IStorageService>();
    private readonly TenantDbContext _db = new(new DbContextOptionsBuilder<TenantDbContext>()
        .UseSqlite("Data Source=:memory:").Options);
    private readonly ServiceProvider _services = new ServiceCollection().AddLogging()
        .AddGhaylCaching(new ConfigurationBuilder().Build()).BuildServiceProvider();

    public async ValueTask InitializeAsync()
    {
        await _db.Database.OpenConnectionAsync(Token);
        await _db.Database.EnsureCreatedAsync(Token);
    }

    public async ValueTask DisposeAsync()
    {
        await _db.DisposeAsync();
        await _services.DisposeAsync();
    }

    [Fact]
    public async Task Current_theme_is_cached_by_tenant_and_reloaded_after_its_owner_writes()
    {
        var north = Service(North);
        var south = Service(South);
        (await north.GetCurrentTenantThemeAsync(Token)).ShouldBe(TenantThemeDto.Default);
        (await south.GetCurrentTenantThemeAsync(Token)).ShouldBe(TenantThemeDto.Default);
        var requested = new TenantThemeDto
        {
            LightPalette = PaletteDto.DefaultLight with { Primary = Color, Surface = "#AABBCC" },
            DarkPalette = PaletteDto.DefaultDark with { Warning = "#EEAA55" },
            Typography = new TypographyDto { FontFamily = "Tahoma, sans-serif", FontSizeBase = 16 },
            Layout = new LayoutDto { BorderRadius = "8px", DefaultElevation = 3 },
            BrandAssets = new BrandAssetsDto { LogoUrl = "/assets/mark.png" },
            IsDefault = true
        };

        await north.UpdateThemeAsync(North, requested, Token);

        var expected = requested with { IsDefault = false, HasStoredTheme = true };
        (await north.GetCurrentTenantThemeAsync(Token)).ShouldBe(expected);
        (await south.GetCurrentTenantThemeAsync(Token)).ShouldBe(TenantThemeDto.Default);
        var persisted = await _db.TenantThemes.AsNoTracking().SingleAsync(Token);
        persisted.TenantId.ShouldBe(North);
        persisted.CreatedBy.ShouldBe(Actor.ToString("D"));
        persisted.LastModifiedBy.ShouldBe(Actor.ToString("D"));

        await north.ResetThemeAsync(North, Token);

        (await north.GetCurrentTenantThemeAsync(Token)).ShouldBe(TenantThemeDto.Default with { HasStoredTheme = true });
        (await south.GetCurrentTenantThemeAsync(Token)).HasStoredTheme.ShouldBeFalse();
        _objects.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task Reset_of_a_missing_row_evicts_its_cached_theme_without_creating_a_replacement()
    {
        var north = Service(North);
        await SeedAsync(North);
        (await north.GetCurrentTenantThemeAsync(Token)).HasStoredTheme.ShouldBeTrue();
        await _db.TenantThemes.ExecuteDeleteAsync(Token);
        (await north.GetCurrentTenantThemeAsync(Token)).HasStoredTheme.ShouldBeTrue();

        await north.ResetThemeAsync(North, Token);

        (await north.GetCurrentTenantThemeAsync(Token)).ShouldBe(TenantThemeDto.Default);
        (await _db.TenantThemes.AnyAsync(Token)).ShouldBeFalse();
    }

    [Fact]
    public async Task Root_switches_the_default_and_refreshes_both_previously_cached_tenants()
    {
        await SeedAsync(North, isDefault: true);
        await SeedAsync(South, color: "#3388AA");
        var root = Service(MultitenancyConstants.Root.Id);
        var north = Service(North);
        var south = Service(South);
        (await root.GetDefaultThemeAsync(Token)).LightPalette.Primary.ShouldBe(Color);
        (await north.GetCurrentTenantThemeAsync(Token)).IsDefault.ShouldBeTrue();
        (await south.GetCurrentTenantThemeAsync(Token)).IsDefault.ShouldBeFalse();

        await root.SetAsDefaultThemeAsync(South, Token);

        _db.ChangeTracker.Entries<TenantTheme>().ShouldBeEmpty();
        (await north.GetCurrentTenantThemeAsync(Token)).IsDefault.ShouldBeFalse();
        var selected = await south.GetCurrentTenantThemeAsync(Token);
        selected.IsDefault.ShouldBeTrue();
        selected.LightPalette.Primary.ShouldBe("#3388AA");
        (await root.GetDefaultThemeAsync(Token)).ShouldBe(selected);
        var defaults = await _db.TenantThemes.AsNoTracking().Where(t => t.IsDefault).ToListAsync(Token);
        defaults.Single().TenantId.ShouldBe(South);
        defaults.Single().LastModifiedBy.ShouldBe(Actor.ToString("D"));
    }

    [Fact]
    public async Task Missing_tenant_theme_uses_builtin_values_without_inheriting_the_selected_tenants_assets()
    {
        await SeedAsync(North, logo: Logo, isDefault: true);
        var south = Service(South);

        var selected = await south.GetDefaultThemeAsync(Token);
        selected.LightPalette.Primary.ShouldBe(Color);
        selected.BrandAssets.LogoUrl.ShouldBe(Logo);
        (await south.GetThemeAsync(South, Token)).ShouldBe(TenantThemeDto.Default);
        (await south.GetCurrentTenantThemeAsync(Token)).ShouldBe(TenantThemeDto.Default);
        (await south.ReadLogoAsync(Token)).ShouldBeNull();
        _objects.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task Unknown_default_target_leaves_the_original_choice_intact_and_untracked()
    {
        await SeedAsync(North, isDefault: true);

        await Should.ThrowAsync<NotFoundException>(() =>
            Service(MultitenancyConstants.Root.Id).SetAsDefaultThemeAsync(South, Token));

        _db.ChangeTracker.Entries<TenantTheme>().ShouldBeEmpty();
        (await _db.TenantThemes.AsNoTracking().SingleAsync(Token)).IsDefault.ShouldBeTrue();
    }

    [Fact]
    public async Task Rejected_promotion_rolls_back_the_previous_defaults_demotion()
    {
        await SeedAsync(North, isDefault: true);
        await SeedAsync(South, color: "#AABBCC");
        await _db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_promotion BEFORE UPDATE ON TenantThemes
            WHEN NEW.IsDefault = 1 AND NEW.TenantId = 'south'
            BEGIN SELECT RAISE(ABORT, 'promotion blocked'); END;
            """, Token);

        await Should.ThrowAsync<DbUpdateException>(() =>
            Service(MultitenancyConstants.Root.Id).SetAsDefaultThemeAsync(South, Token));

        _db.ChangeTracker.Entries<TenantTheme>().ShouldBeEmpty();
        var current = await _db.TenantThemes.AsNoTracking().SingleAsync(t => t.IsDefault, Token);
        current.TenantId.ShouldBe(North);
        current.LastModifiedBy.ShouldBeNull();
    }

    [Theory]
    [InlineData(North, true)]
    [InlineData("ROOT", true)]
    [InlineData("root", false)]
    public async Task Only_an_authenticated_root_actor_can_choose_a_default(string tenant, bool authenticated)
    {
        await SeedAsync(North);

        await Should.ThrowAsync<ForbiddenException>(() =>
            Service(tenant, authenticated).SetAsDefaultThemeAsync(North, Token));

        (await _db.TenantThemes.AsNoTracking().SingleAsync(Token)).IsDefault.ShouldBeFalse();
    }

    [Theory]
    [InlineData(South)]
    [InlineData("NORTH")]
    [InlineData("root")]
    public async Task Another_scope_cannot_update_or_reset_an_existing_theme(string scope)
    {
        await SeedAsync(North, logo: Logo);
        var service = Service(scope);
        var proposed = new TenantThemeDto { BrandAssets = new BrandAssetsDto { Logo = Image("new.png") } };

        await Should.ThrowAsync<ForbiddenException>(() => service.UpdateThemeAsync(North, proposed, Token));
        await Should.ThrowAsync<ForbiddenException>(() => service.ResetThemeAsync(North, Token));

        var stored = await _db.TenantThemes.AsNoTracking().SingleAsync(Token);
        stored.LogoUrl.ShouldBe(Logo);
        stored.PrimaryColor.ShouldBe(Color);
        _objects.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task Missing_scope_cannot_load_a_current_theme()
    {
        await Should.ThrowAsync<InvalidOperationException>(() => Service(null).GetCurrentTenantThemeAsync(Token));
    }

    [Theory]
    [InlineData(null, North, true)]
    [InlineData(North, South, true)]
    [InlineData(North, "NORTH", true)]
    [InlineData(North, North, false)]
    public async Task Report_logo_requires_matching_authenticated_tenant_before_storage(
        string? scope, string actorTenant, bool authenticated)
    {
        await SeedAsync(North, logo: Logo);

        await Should.ThrowAsync<ForbiddenException>(() => Service(scope, authenticated, actorTenant).ReadLogoAsync(Token));

        _objects.ReceivedCalls().ShouldBeEmpty();
    }

    [Fact]
    public async Task Real_local_uploads_round_trip_and_are_retired_only_when_they_leave_the_theme()
    {
        var directory = Directory.CreateTempSubdirectory("theme-assets-");
        try
        {
            var host = Substitute.For<IWebHostEnvironment>();
            host.WebRootPath.Returns(directory.FullName);
            var store = new LocalStorageService(host);
            var service = Service(North, storage: store);
            var assets = new BrandAssetsDto
            {
                Logo = Image("light.png"),
                LogoDark = Image("dark.png"),
                Favicon = Image("tab.png")
            };
            await service.UpdateThemeAsync(North, new TenantThemeDto { BrandAssets = assets }, Token);

            var saved = (await service.GetCurrentTenantThemeAsync(Token)).BrandAssets;
            var light = saved.LogoUrl.ShouldNotBeNull();
            var dark = saved.LogoDarkUrl.ShouldNotBeNull();
            var icon = saved.FaviconUrl.ShouldNotBeNull();
            light.ShouldEndWith("_light.png");
            dark.ShouldEndWith("_dark.png");
            icon.ShouldEndWith("_tab.png");
            (await service.ReadLogoAsync(Token)).ShouldBe(assets.Logo.Data.ToArray());

            await service.UpdateThemeAsync(North, new TenantThemeDto
            {
                BrandAssets = new BrandAssetsDto { LogoUrl = light, DeleteLogoDark = true, FaviconUrl = " " }
            }, Token);

            (await store.ExistsAsync(light, Token)).ShouldBeTrue();
            (await store.ExistsAsync(dark, Token)).ShouldBeFalse();
            (await store.ExistsAsync(icon, Token)).ShouldBeTrue();
            (await service.GetCurrentTenantThemeAsync(Token)).BrandAssets.ShouldBe(
                new BrandAssetsDto { LogoUrl = light, FaviconUrl = icon });

            await service.ResetThemeAsync(North, Token);

            (await service.ReadLogoAsync(Token)).ShouldBeNull();
            (await store.ExistsAsync(light, Token)).ShouldBeFalse();
            (await store.ExistsAsync(icon, Token)).ShouldBeFalse();
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("data:image/png;base64,AA==")]
    [InlineData(Icon)]
    [InlineData("https://assets.example.invalid/" + Logo)]
    [InlineData("relative.png")]
    public async Task Client_cannot_claim_an_upload_key_or_replace_the_image_with_an_invalid_reference(
        string proposed)
    {
        await SeedAsync(North, logo: Logo);
        var service = Service(North);

        await service.UpdateThemeAsync(North, new TenantThemeDto
        {
            BrandAssets = new BrandAssetsDto { LogoUrl = proposed, LogoDarkUrl = "  /brand/night.png  " }
        }, Token);

        var saved = await _db.TenantThemes.AsNoTracking().SingleAsync(Token);
        saved.LogoUrl.ShouldBe(Logo);
        saved.LogoDarkUrl.ShouldBe("/brand/night.png");
        await _objects.DidNotReceive().RemoveAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Shared_objects_survive_until_the_last_tenant_and_slot_release_them()
    {
        await SeedAsync(North, logo: Logo, dark: Logo, icon: Icon);
        await SeedAsync(South, icon: Logo);

        await Service(North).ResetThemeAsync(North, Token);

        await _objects.Received(1).RemoveAsync(Icon, Token);
        await _objects.DidNotReceive().RemoveAsync(Logo, Arg.Any<CancellationToken>());
        (await Service(South).GetCurrentTenantThemeAsync(Token)).BrandAssets.FaviconUrl.ShouldBe(Logo);

        await Service(South).ResetThemeAsync(South, Token);

        await _objects.Received(1).RemoveAsync(Logo, Token);
    }

    [Fact]
    public async Task Invalid_second_upload_discards_only_the_successfully_staged_object()
    {
        var first = Image("first.png");
        var second = Image("second.png");
        _objects.UploadAsync<TenantTheme>(first, FileType.Image, Token).Returns(Logo);
        _objects.UploadAsync<TenantTheme>(second, FileType.Image, Token).Returns("unowned.png");
        var proposed = new TenantThemeDto { BrandAssets = new BrandAssetsDto { Logo = first, LogoDark = second } };

        await Should.ThrowAsync<InvalidOperationException>(() => Service(North).UpdateThemeAsync(North, proposed, Token));

        _db.ChangeTracker.Entries<TenantTheme>().ShouldBeEmpty();
        (await _db.TenantThemes.AnyAsync(Token)).ShouldBeFalse();
        await _objects.Received(1).RemoveAsync(Logo, CancellationToken.None);
        await _objects.DidNotReceive().RemoveAsync("unowned.png", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_write_detaches_changes_and_preserves_the_previously_committed_image(bool reset)
    {
        await SeedAsync(North, logo: Logo);
        await _db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER reject_change BEFORE UPDATE ON TenantThemes
            BEGIN SELECT RAISE(ABORT, 'write blocked'); END;
            """, Token);
        var service = Service(North);
        var upload = Image("updated.png");
        var replacement = StorageUploadKeys.NewKey<TenantTheme>("updated.png");
        _objects.UploadAsync<TenantTheme>(upload, FileType.Image, Token).Returns(replacement);
        var proposed = new TenantThemeDto { BrandAssets = new BrandAssetsDto { Logo = upload } };

        await Should.ThrowAsync<DbUpdateException>(() =>
            reset ? service.ResetThemeAsync(North, Token) : service.UpdateThemeAsync(North, proposed, Token));

        _db.ChangeTracker.Entries<TenantTheme>().ShouldBeEmpty();
        var saved = await _db.TenantThemes.AsNoTracking().SingleAsync(Token);
        saved.LogoUrl.ShouldBe(Logo);
        saved.PrimaryColor.ShouldBe(Color);
        await _objects.DidNotReceive().RemoveAsync(Logo, Arg.Any<CancellationToken>());
        await _objects.Received(reset ? 0 : 1).RemoveAsync(replacement, CancellationToken.None);
    }

    [Fact]
    public async Task One_retirement_failure_does_not_undo_committed_changes_or_block_the_next_object()
    {
        await SeedAsync(North, logo: Logo, dark: Logo, icon: Icon);
        _objects.RemoveAsync(Logo, Token).Returns(Task.FromException(new IOException("test removal failed")));

        await Service(North).ResetThemeAsync(North, Token);

        await _objects.Received(1).RemoveAsync(Logo, Token);
        await _objects.Received(1).RemoveAsync(Icon, Token);
        var persisted = await _db.TenantThemes.AsNoTracking().SingleAsync(Token);
        persisted.LogoUrl.ShouldBeNull();
        persisted.LogoDarkUrl.ShouldBeNull();
        persisted.FaviconUrl.ShouldBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("/brand/day.png")]
    [InlineData("https://assets.example.invalid/brand/day.png")]
    [InlineData("public/uploads/other/1ef146b90cfb4ddb890872f47ff705fb_mark.png")]
    public async Task Reports_skip_external_or_unowned_references_without_contacting_storage(string? logo)
    {
        await SeedAsync(North, logo: logo);

        (await Service(North).ReadLogoAsync(Token)).ShouldBeNull();

        _objects.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(LogoLimit + 1)]
    public async Task Report_size_gate_rejects_empty_or_oversized_objects_before_download(int declared)
    {
        await SeedAsync(North, logo: Logo);
        _objects.GetSizeAsync(Logo, Token).Returns((long)declared);

        (await Service(North).ReadLogoAsync(Token)).ShouldBeNull();

        await _objects.Received(1).GetSizeAsync(Logo, Token);
        await _objects.DidNotReceive().DownloadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(LogoLimit)]
    [InlineData(LogoLimit + 1)]
    public async Task Reports_use_the_logical_key_and_bound_the_actual_stream_with_missing_length(int size)
    {
        await SeedAsync(North, logo: "https://assets.example.invalid/prefix/" + Logo + "?revision=2");
        _objects.GetSizeAsync(Logo, Token).Returns((long)LogoLimit);
        var bytes = new byte[size];
        bytes[^1] = 91;
        using var stream = new MemoryStream(bytes, writable: false);
        _objects.DownloadAsync(Logo, Token).Returns(new FileDownloadResponse
        {
            ContentLength = null,
            Stream = stream,
            FileName = Path.GetFileName(Logo),
            ContentType = "image/png"
        });

        var result = await Service(North).ReadLogoAsync(Token);

        await _objects.Received(1).DownloadAsync(Logo, Token);
        if (size == LogoLimit)
        {
            result.ShouldNotBeNull().AsSpan().SequenceEqual(bytes).ShouldBeTrue();
        }
        else
        {
            result.ShouldBeNull();
        }

        stream.CanRead.ShouldBeFalse();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Report_logo_removed_after_size_lookup_is_absent(bool throws)
    {
        await SeedAsync(North, logo: Logo);
        _objects.GetSizeAsync(Logo, Token).Returns(32L);
        _objects.DownloadAsync(Logo, Token).Returns(throws
            ? Task.FromException<FileDownloadResponse?>(new FileNotFoundException())
            : Task.FromResult<FileDownloadResponse?>(null));

        (await Service(North).ReadLogoAsync(Token)).ShouldBeNull();

        await _objects.Received(1).DownloadAsync(Logo, Token);
    }

    [Fact]
    public async Task Interrupted_report_read_releases_the_stream_and_propagates_the_storage_failure()
    {
        await SeedAsync(North, logo: Logo);
        _objects.GetSizeAsync(Logo, Token).Returns(32L);
        using var stream = new InterruptedLogo();
        _objects.DownloadAsync(Logo, Token).Returns(new FileDownloadResponse
        {
            ContentLength = 32,
            Stream = stream,
            FileName = Path.GetFileName(Logo),
            ContentType = "image/png"
        });

        var error = await Should.ThrowAsync<IOException>(() => Service(North).ReadLogoAsync(Token));

        error.ShouldBeSameAs(stream.Failure);
        stream.CanRead.ShouldBeFalse();
    }

    private sealed class InterruptedLogo() : MemoryStream([0x89, 0x50, 0x4E, 0x47], writable: false)
    {
        public IOException Failure { get; } = new("Interrupted read");

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => Position == 0 ? base.ReadAsync(buffer, cancellationToken) : ValueTask.FromException<int>(Failure);
    }

    private TenantThemeService Service(string? scope, bool authenticated = true,
        string? actorTenant = null, IStorageService? storage = null)
    {
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        var tenant = scope is null ? null : new AppTenantInfo(scope, scope);
        accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(tenant));
        var actor = Substitute.For<ICurrentUser>();
        actor.IsAuthenticated().Returns(authenticated);
        actor.GetTenant().Returns(actorTenant ?? scope);
        actor.GetUserId().Returns(Actor);
        return new TenantThemeService(_services.GetRequiredService<HybridCache>(), _db, accessor,
            storage ?? _objects, NullLogger<TenantThemeService>.Instance, actor);
    }

    private async Task SeedAsync(string tenant, string? logo = null, string? dark = null,
        string? icon = null, string color = Color, bool isDefault = false)
    {
        var theme = TenantTheme.Create(tenant);
        theme.PrimaryColor = color;
        theme.IsDefault = isDefault;
        theme.LogoUrl = logo;
        theme.LogoDarkUrl = dark;
        theme.FaviconUrl = icon;
        _db.TenantThemes.Add(theme);
        await _db.SaveChangesAsync(Token);
        _db.ChangeTracker.Clear();
    }

    private static FileUploadRequest Image(string name) => new()
    {
        FileName = name,
        ContentType = "image/png",
        Data = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x21]
    };
}
