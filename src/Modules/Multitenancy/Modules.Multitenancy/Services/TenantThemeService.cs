using System.Data;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Caching;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Multitenancy.Domain;
using GhaylStack.Modules.Multitenancy.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Multitenancy.Services;

public sealed partial class TenantThemeService(
    HybridCache cache,
    TenantDbContext dbContext,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
    IStorageService storageService,
    ILogger<TenantThemeService> logger,
    ICurrentUser currentUser) : ITenantThemeService, ITenantReportBrand
{
    private static readonly HybridCacheEntryOptions CacheLifetime = new()
    {
        Expiration = TimeSpan.FromHours(1),
        LocalCacheExpiration = TimeSpan.FromMinutes(2)
    };

    public Task<TenantThemeDto> GetThemeAsync(string tenantId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return cache.GetOrCreateAsync(CacheKeys.TenantTheme(tenantId), async token =>
        {
            var entity = await dbContext.TenantThemes.AsNoTracking()
                .SingleOrDefaultAsync(t => t.TenantId == tenantId, token).ConfigureAwait(false);
            return TenantThemeMapping.Read(entity);
        }, CacheLifetime, [CacheKeys.Tags.Themes, CacheKeys.Tags.Tenant(tenantId)], ct).AsTask();
    }

    public Task<TenantThemeDto> GetCurrentTenantThemeAsync(CancellationToken ct = default)
    {
        var id = tenantAccessor.MultiTenantContext.TenantInfo?.Id;
        if (string.IsNullOrWhiteSpace(id))
        {
            throw new InvalidOperationException("A tenant is required to load the current theme.");
        }

        return GetThemeAsync(id, ct);
    }

    public Task<TenantThemeDto> GetDefaultThemeAsync(CancellationToken ct = default)
        => cache.GetOrCreateAsync(CacheKeys.DefaultTheme, async token =>
        {
            var entity = await dbContext.TenantThemes.AsNoTracking()
                .SingleOrDefaultAsync(t => t.IsDefault, token).ConfigureAwait(false);
            return TenantThemeMapping.Read(entity);
        }, CacheLifetime, [CacheKeys.Tags.Themes], ct).AsTask();

    public async Task UpdateThemeAsync(string tenantId, TenantThemeDto theme, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        ArgumentNullException.ThrowIfNull(theme);
        RequireOwner(tenantId);
        var actor = Actor();
        var entity = await dbContext.TenantThemes.SingleOrDefaultAsync(t => t.TenantId == tenantId, ct)
            .ConfigureAwait(false);
        if (entity is null)
        {
            entity = TenantTheme.Create(tenantId, actor);
            dbContext.TenantThemes.Add(entity);
        }

        var previous = StoredAssets(entity);
        var staged = new List<string>(3);
        try
        {
            var assets = theme.BrandAssets;
            entity.LogoUrl = await ResolveAssetAsync(entity.LogoUrl, assets.Logo, assets.DeleteLogo,
                assets.LogoUrl, staged, ct).ConfigureAwait(false);
            entity.LogoDarkUrl = await ResolveAssetAsync(entity.LogoDarkUrl, assets.LogoDark, assets.DeleteLogoDark,
                assets.LogoDarkUrl, staged, ct).ConfigureAwait(false);
            entity.FaviconUrl = await ResolveAssetAsync(entity.FaviconUrl, assets.Favicon, assets.DeleteFavicon,
                assets.FaviconUrl, staged, ct).ConfigureAwait(false);

            TenantThemeMapping.ApplyStyle(theme, entity);
            entity.Update(actor);
            await dbContext.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            dbContext.Entry(entity).State = EntityState.Detached;
            await RemoveUnusedAsync(staged, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        await InvalidateCacheAsync(tenantId, CancellationToken.None).ConfigureAwait(false);
        await RemoveUnusedAsync(previous, ct).ConfigureAwait(false);
    }

    public async Task ResetThemeAsync(string tenantId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        RequireOwner(tenantId);
        var entity = await dbContext.TenantThemes.SingleOrDefaultAsync(t => t.TenantId == tenantId, ct)
            .ConfigureAwait(false);
        if (entity is null)
        {
            await InvalidateCacheAsync(tenantId, ct).ConfigureAwait(false);
            return;
        }

        var previous = StoredAssets(entity);
        try
        {
            entity.ResetToDefaults();
            entity.Update(Actor());
            await dbContext.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            dbContext.Entry(entity).State = EntityState.Detached;
            throw;
        }

        await InvalidateCacheAsync(tenantId, CancellationToken.None).ConfigureAwait(false);
        await RemoveUnusedAsync(previous, ct).ConfigureAwait(false);
    }

    public async Task SetAsDefaultThemeAsync(string tenantId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        if (!currentUser.IsAuthenticated() ||
            !string.Equals(currentUser.GetTenant(), MultitenancyConstants.Root.Id, StringComparison.Ordinal))
        {
            throw new ForbiddenException().Localized<MultitenancyResources>("Multitenancy.OnlyRootCanSetDefaultTheme");
        }

        var changed = await dbContext.Database.CreateExecutionStrategy().ExecuteAsync(async token =>
        {
            if (!dbContext.Database.IsRelational())
            {
                return await ChooseDefaultAsync(tenantId, token).ConfigureAwait(false);
            }

            var tx = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, token)
                .ConfigureAwait(false);
            await using var lifetime = tx.ConfigureAwait(false);
            var ids = await ChooseDefaultAsync(tenantId, token).ConfigureAwait(false);
            await tx.CommitAsync(token).ConfigureAwait(false);
            return ids;
        }, ct).ConfigureAwait(false);

        await cache.RemoveAsync(CacheKeys.DefaultTheme, CancellationToken.None).ConfigureAwait(false);
        foreach (var id in changed)
        {
            await InvalidateTenantAsync(id, CancellationToken.None).ConfigureAwait(false);
        }
    }

    public async Task InvalidateCacheAsync(string tenantId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        await InvalidateTenantAsync(tenantId, ct).ConfigureAwait(false);
        await cache.RemoveAsync(CacheKeys.DefaultTheme, ct).ConfigureAwait(false);
    }

    public async Task<byte[]?> ReadLogoAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenantId = tenantAccessor.MultiTenantContext.TenantInfo?.Id;
        if (string.IsNullOrWhiteSpace(tenantId) || !currentUser.IsAuthenticated() ||
            !string.Equals(currentUser.GetTenant(), tenantId, StringComparison.Ordinal))
        {
            throw new ForbiddenException();
        }

        var stored = await dbContext.TenantThemes.AsNoTracking()
            .Where(t => t.TenantId == tenantId).Select(t => t.LogoUrl)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(stored) || !StorageUploadKeys.IsUploadOf<TenantTheme>(stored) ||
            TenantLogoBytes.ObjectKey(stored) is not { } key)
        {
            return null;
        }

        try
        {
            var size = await storageService.GetSizeAsync(key, cancellationToken).ConfigureAwait(false);
            if (!TenantLogoBytes.IsAllowedSize(size))
            {
                return null;
            }

            var file = await storageService.DownloadAsync(key, cancellationToken).ConfigureAwait(false);
            if (file?.Stream is not { } stream)
            {
                return null;
            }

            await using var lifetime = stream.ConfigureAwait(false);
            return await TenantLogoBytes.ReadAsync(stream, file.ContentLength, cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            // A logo can be removed between metadata lookup and download.
            return null;
        }
    }

    private async Task<string[]> ChooseDefaultAsync(string tenantId, CancellationToken ct)
    {
        var choices = await dbContext.TenantThemes.Where(t => t.TenantId == tenantId || t.IsDefault)
            .ToListAsync(ct).ConfigureAwait(false);
        try
        {
            var chosen = choices.SingleOrDefault(t => string.Equals(t.TenantId, tenantId, StringComparison.Ordinal))
                ?? throw new NotFoundException().Localized<MultitenancyResources>("Multitenancy.TenantThemeNotFound", tenantId);

            var actor = Actor();
            foreach (var previous in choices.Where(t => !ReferenceEquals(t, chosen)))
            {
                previous.IsDefault = false;
                previous.Update(actor);
            }

            if (choices.Count > 1 && dbContext.Database.IsRelational())
            {
                await dbContext.SaveChangesAsync(ct).ConfigureAwait(false);
            }

            chosen.IsDefault = true;
            chosen.Update(actor);
            await dbContext.SaveChangesAsync(ct).ConfigureAwait(false);
            return choices.Select(static t => t.TenantId).ToArray();
        }
        finally
        {
            foreach (var entity in choices)
            {
                dbContext.Entry(entity).State = EntityState.Detached;
            }
        }
    }

    private void RequireOwner(string id)
    {
        var scope = tenantAccessor.MultiTenantContext.TenantInfo?.Id;
        if (scope is not null && !string.Equals(scope, id, StringComparison.Ordinal))
        {
            throw new ForbiddenException();
        }
    }

    private string? Actor()
    {
        var id = currentUser.IsAuthenticated() ? currentUser.GetUserId() : Guid.Empty;
        return id == Guid.Empty ? null : id.ToString("D");
    }

    private async Task InvalidateTenantAsync(string tenantId, CancellationToken ct)
    {
        await cache.RemoveAsync(CacheKeys.TenantTheme(tenantId), ct).ConfigureAwait(false);
        await cache.RemoveByTagAsync(CacheKeys.Tags.Tenant(tenantId), ct).ConfigureAwait(false);
    }

    private static string[] StoredAssets(TenantTheme theme)
        => new[] { theme.LogoUrl, theme.LogoDarkUrl, theme.FaviconUrl }
            .OfType<string>().Where(StorageUploadKeys.IsUploadOf<TenantTheme>).Distinct(StringComparer.Ordinal).ToArray();

    private async Task<string?> ResolveAssetAsync(string? current, FileUploadRequest? upload,
        bool delete, string? supplied, List<string> staged, CancellationToken ct)
    {
        if (upload is not null)
        {
            var stored = await storageService.UploadAsync<TenantTheme>(upload, FileType.Image, ct).ConfigureAwait(false);
            if (!StorageUploadKeys.IsUploadOf<TenantTheme>(stored))
            {
                throw new InvalidOperationException("Storage returned an invalid tenant theme asset.");
            }

            staged.Add(stored);
            return stored;
        }

        if (delete)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(supplied) || string.Equals(supplied, current, StringComparison.Ordinal))
        {
            return current;
        }

        var value = supplied.Trim();
        if (value.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith(StorageUploadKeys.UploadBasePath + "/", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("/" + StorageUploadKeys.UploadBasePath + "/", StringComparison.OrdinalIgnoreCase) ||
            StorageUploadKeys.IsUploadOf<TenantTheme>(value) || !ClientImageUrl.IsValid(value))
        {
            return current;
        }

        return value;
    }

    private async Task RemoveUnusedAsync(IEnumerable<string> keys, CancellationToken ct)
    {
        foreach (var key in keys)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                // Check the committed catalog, including other tenants and all
                // three slots, before releasing a previously owned object.
                if (!await dbContext.TenantThemes.AnyAsync(
                    t => t.LogoUrl == key || t.LogoDarkUrl == key || t.FaviconUrl == key, ct).ConfigureAwait(false))
                {
                    await storageService.RemoveAsync(key, ct).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                CleanupFailed(logger, ex.GetType().Name);
            }
        }
    }

    [LoggerMessage(12004, LogLevel.Warning, "Could not release an unused theme asset ({ErrorType})")]
    private static partial void CleanupFailed(ILogger logger, string errorType);
}
