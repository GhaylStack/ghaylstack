using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Storage;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Framework.Storage;
using GhaylStack.Modules.Identity.Contracts.DTOs;
using GhaylStack.Modules.Identity.Contracts.Services;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Localization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Services;

internal sealed class UserProfileService(
    UserManager<GhaylUser> userManager,
    SignInManager<GhaylUser> signInManager,
    IStorageService storageService,
    IMultiTenantContextAccessor<AppTenantInfo> multiTenantContextAccessor,
    IRequestContextService requestContext,
    IdentityErrorDescriber errorDescriber) : IUserProfileService
{
    private IQueryable<GhaylUser> Users => AccountScope.Users(userManager,
        AccountScope.RequireTenant(multiTenantContextAccessor.MultiTenantContext.TenantInfo?.Id));

    public async Task<UserDto> GetAsync(string userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = await Users.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == userId, cancellationToken)
            .ConfigureAwait(false) ?? throw new NotFoundException().Localized<IdentityResources>("Identity.UserNotFound");
        return new UserDto
        {
            Id = user.Id,
            UserName = user.UserName,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Email = user.Email,
            EmailConfirmed = user.EmailConfirmed,
            PhoneNumber = user.PhoneNumber,
            TwoFactorEnabled = user.TwoFactorEnabled,
            IsActive = user.IsActive,
            ImageUrl = Resolve(user.ImageUrl),
            Locale = user.Locale,
            ProfileVersion = Version(user),
        };
    }

    public Task<int> GetCountAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Users.CountAsync(cancellationToken);
    }

    public async Task<List<UserDto>> GetListAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entries = await Users.Select(user => new
        {
            user.Id, user.UserName, user.FirstName, user.LastName, user.Email, user.ImageUrl, user.IsActive,
        }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return entries.ConvertAll(user => new UserDto
        {
            Id = user.Id,
            UserName = user.UserName,
            FirstName = user.FirstName,
            LastName = user.LastName,
            Email = user.Email,
            ImageUrl = Resolve(user.ImageUrl),
            IsActive = user.IsActive,
        });
    }

    public async Task UpdateAsync(
        string userId, string firstName, string lastName, string phoneNumber, FileUploadRequest image,
        bool deleteCurrentImage, string? locale, IReadOnlyList<string>? expectedConcurrencyStamps,
        CancellationToken cancellationToken = default)
    {
        var user = await LoadAsync(userId, cancellationToken).ConfigureAwait(false);
        if (expectedConcurrencyStamps is not null &&
            !expectedConcurrencyStamps.Contains(Version(user), StringComparer.Ordinal))
        {
            throw Changed();
        }

        var before = user.ImageUrl;
        var next = deleteCurrentImage ? null : before;
        string? uploaded = null;
        if (image?.Data is { Count: > 0 })
        {
            uploaded = await storageService.UploadAsync<GhaylUser>(image, FileType.Image, cancellationToken)
                .ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(uploaded) || !Uri.TryCreate(uploaded, UriKind.RelativeOrAbsolute, out next))
            {
                throw AccountScope.UpdateProfileImageFailed();
            }

            if (cancellationToken.IsCancellationRequested && uploaded != before?.OriginalString)
            {
                await RemoveManagedAsync(uploaded, CancellationToken.None).ConfigureAwait(false);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        var previous = (user.FirstName, user.LastName, user.Locale, user.PhoneNumber, user.PhoneNumberConfirmed,
            user.SecurityStamp);
        user.FirstName = firstName;
        user.LastName = lastName;
        user.ImageUrl = next;
        if (!string.IsNullOrWhiteSpace(locale))
        {
            user.Locale = locale;
        }

        bool phoneChanged = !string.Equals(user.PhoneNumber, phoneNumber, StringComparison.Ordinal);
        if (phoneChanged)
        {
            user.PhoneNumber = phoneNumber;
            user.PhoneNumberConfirmed = false;
        }

        // Persist the changed contact, verification flag and other fields together.
        var result = phoneChanged && userManager.SupportsUserSecurityStamp
            ? await userManager.UpdateSecurityStampAsync(user).ConfigureAwait(false)
            : await userManager.UpdateAsync(user).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            (user.FirstName, user.LastName, user.Locale, user.PhoneNumber, user.PhoneNumberConfirmed,
                user.SecurityStamp) = previous;
            user.ImageUrl = before;
            if (uploaded is not null && uploaded != before?.OriginalString)
            {
                await RemoveManagedAsync(uploaded, CancellationToken.None).ConfigureAwait(false);
            }

            throw Failure(result, imageOnly: false);
        }

        await signInManager.RefreshSignInAsync(user).ConfigureAwait(false);
        if ((deleteCurrentImage || uploaded is not null) && before is not null &&
            before.OriginalString != next?.OriginalString)
        {
            await RemoveManagedAsync(before.OriginalString, cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task SetImageUrlAsync(string userId, string? imageUrl, CancellationToken cancellationToken)
    {
        var user = await LoadAsync(userId, cancellationToken).ConfigureAwait(false);
        var previous = user.ImageUrl;
        Uri? next = null;
        if (!string.IsNullOrWhiteSpace(imageUrl))
        {
            if (imageUrl == previous?.OriginalString)
            {
                next = previous;
            }
            else if (!ClientImageUrl.IsValid(imageUrl) ||
                !Uri.TryCreate(imageUrl, UriKind.RelativeOrAbsolute, out next) ||
                IsManagedReference(next))
            {
                throw AccountScope.ProfileImageUrlNotAllowed();
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        user.ImageUrl = next;
        var result = await userManager.UpdateAsync(user).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            user.ImageUrl = previous;
            throw Failure(result, imageOnly: true);
        }

        await signInManager.RefreshSignInAsync(user).ConfigureAwait(false);
    }

    public Task<bool> ExistsWithEmailAsync(
        string email, string? exceptId = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? normalized = userManager.NormalizeEmail(email);
        return Users.AnyAsync(user => user.NormalizedEmail == normalized && user.Id != exceptId, cancellationToken);
    }

    public async Task<bool> ExistsWithNameAsync(string name, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scoped = Users;
        var match = await userManager.FindByNameAsync(name).ConfigureAwait(false);
        return match is not null && await scoped.AnyAsync(user => user.Id == match.Id, cancellationToken)
            .ConfigureAwait(false);
    }

    public Task<bool> ExistsWithPhoneNumberAsync(
        string phoneNumber, string? exceptId = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Users.AnyAsync(user => user.PhoneNumber == phoneNumber && user.Id != exceptId, cancellationToken);
    }

    private async Task<GhaylUser> LoadAsync(string userId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return await Users.SingleOrDefaultAsync(user => user.Id == userId, cancellationToken)
            .ConfigureAwait(false) ?? throw new NotFoundException().Localized<IdentityResources>("Identity.UserNotFound");
    }

    private static string Version(GhaylUser user)
    {
        string?[] fields = [user.FirstName, user.LastName, user.PhoneNumber, user.ImageUrl?.OriginalString, user.Locale];
        var key = Encoding.UTF8.GetBytes(user.SecurityStamp ?? string.Empty);
        try
        {
            return Convert.ToHexStringLower(HMACSHA256.HashData(key, JsonSerializer.SerializeToUtf8Bytes(fields)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static bool IsManagedReference(Uri image)
    {
        if (StorageUploadKeys.IsUploadOf<GhaylUser>(image.OriginalString))
        {
            return true;
        }

        // A URL prefix, query string or escaped separator must not turn another user's key into an external URL.
        string path = image.IsAbsoluteUri
            ? image.GetComponents(UriComponents.Path, UriFormat.Unescaped)
            : Uri.UnescapeDataString(image.OriginalString.Split(['?', '#'], 2, StringSplitOptions.None)[0]);
        return StorageUploadKeys.IsUploadOf<GhaylUser>(path.TrimStart('/'));
    }

    private string? Resolve(Uri? image)
    {
        if (image is null || image.IsAbsoluteUri)
        {
            return image?.OriginalString;
        }

        if (image.OriginalString.StartsWith("//", StringComparison.Ordinal) ||
            image.OriginalString.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }

        if (AccountLinks.TryOrigin(requestContext.Origin, out var origin) &&
            Uri.TryCreate(origin, image, out var combined) && combined.Authority == origin.Authority &&
            combined.Scheme == origin.Scheme && combined.UserInfo.Length == 0)
        {
            return combined.AbsoluteUri;
        }

        return image.OriginalString;
    }

    private async Task RemoveManagedAsync(string key, CancellationToken cancellationToken)
    {
        if (!StorageUploadKeys.IsUploadOf<GhaylUser>(key))
        {
            return;
        }

        try
        {
            var location = new Uri(key, UriKind.RelativeOrAbsolute);
            if (!await Users.AnyAsync(user => user.ImageUrl == location, cancellationToken).ConfigureAwait(false))
            {
                await storageService.RemoveAsync(key, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Never misreport the profile write or include a storage key in diagnostics.
            Activity.Current?.AddEvent(new ActivityEvent("Identity.AvatarCleanupFailed"));
        }
    }

    private CustomException Failure(IdentityResult result, bool imageOnly)
    {
        string conflict = errorDescriber.ConcurrencyFailure().Code;
        if (result.Errors.Any(error => error.Code == conflict))
        {
            return Changed();
        }

        return imageOnly ? AccountScope.UpdateProfileImageFailed() : AccountScope.UpdateProfileFailed();
    }

    private static CustomException Changed() =>
        new CustomException("Identity.ProfileChangedSinceLoaded", errors: null, HttpStatusCode.PreconditionFailed)
            .Localized<IdentityResources>("Identity.ProfileChangedSinceLoaded");
}
