using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Modules.Files.Contracts.Events;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Identity.Data;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Identity.Events;

public sealed class FileStorageKeyChangedAvatarHandler(IdentityDbContext db)
    : IIntegrationEventHandler<FileStorageKeyChangedIntegrationEvent>
{
    public async Task HandleAsync(FileStorageKeyChangedIntegrationEvent @event, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(@event);
        ct.ThrowIfCancellationRequested();

        var tenantId = db.TenantInfo?.Id;
        if (string.IsNullOrWhiteSpace(tenantId)
            || !string.Equals(tenantId, @event.TenantId, StringComparison.Ordinal)
            || !string.Equals(@event.OwnerType, "User", StringComparison.OrdinalIgnoreCase)
            || @event.OwnerId is not Guid ownerId || ownerId == Guid.Empty
            || string.IsNullOrWhiteSpace(@event.OldStorageKey))
        {
            return;
        }

        var userId = ownerId.ToString("D");
        var account = await db.Users.AsTracking()
            .SingleOrDefaultAsync(user => user.Id == userId && EF.Property<string>(user, "TenantId") == tenantId, ct)
            .ConfigureAwait(false);
        if (account?.ImageUrl is not Uri current || !HasKey(current, @event))
        {
            return;
        }

        var candidate = @event.ResolveUrl(current.OriginalString);
        if (string.Equals(candidate, current.OriginalString, StringComparison.Ordinal)
            || !TryGetImage(candidate, out var replacement))
        {
            return;
        }

        // Identity checks the original stamp at save time. Advance it so concurrent
        // profile changes and a second delivery cannot both commit from this read.
        var entry = db.Entry(account);
        var imageField = entry.Property(user => user.ImageUrl);
        var stampField = entry.Property(user => user.ConcurrencyStamp);
        var imageWasModified = imageField.IsModified;
        var stampWasModified = stampField.IsModified;
        var stamp = account.ConcurrencyStamp;
        account.ImageUrl = replacement;
        account.ConcurrencyStamp = Guid.NewGuid().ToString("N");
        try
        {
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
        }
        catch (Exception error)
        {
            account.ImageUrl = current;
            account.ConcurrencyStamp = stamp;
            imageField.IsModified = imageWasModified;
            stampField.IsModified = stampWasModified;
            if (error is DbUpdateConcurrencyException && entry.State == EntityState.Unchanged)
            {
                // A retry on this context must observe the winner's avatar.
                entry.State = EntityState.Detached;
            }

            throw;
        }
    }

    private static bool HasKey(Uri image, FileStorageKeyChangedIntegrationEvent move)
    {
        var path = image.IsAbsoluteUri ? image.AbsolutePath : image.OriginalString;
        var key = move.OldStorageKey.TrimStart('/');
        if (key.Length == 0 || image.OriginalString.AsSpan().IndexOfAny('?', '#') >= 0)
        {
            return false;
        }

        if (string.Equals(path.TrimStart('/'), key, StringComparison.Ordinal))
        {
            return true;
        }

        // Earlier path-style URLs carry one bucket name between the origin and the key.
        // Only a verified public move of this exact asset may replace that origin.
        if (!image.IsAbsoluteUri || image.Scheme is not ("https" or "http") || image.UserInfo.Length != 0 ||
            image.OriginalString.IndexOf('/', image.Scheme.Length + 3, StringComparison.Ordinal) != image.OriginalString.Length - path.Length ||
            !image.OriginalString.EndsWith(path, StringComparison.Ordinal) ||
            !path.EndsWith("/" + key, StringComparison.Ordinal) || !IsPublicMove(move, key))
        {
            return false;
        }

        var bucket = path[1..^(key.Length + 1)];
        return bucket.Length is >= 3 and <= 63 && bucket is not ("public" or "private" or "staging")
            && bucket.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '.');
    }

    private static bool IsPublicMove(FileStorageKeyChangedIntegrationEvent move, string key)
    {
        if (move.Source != "Files" || move.Visibility != Visibility.Public || move.FileAssetId == Guid.Empty ||
            string.IsNullOrWhiteSpace(move.NewPublicUrl) || string.IsNullOrEmpty(move.NewStorageKey) ||
            !key.StartsWith($"tenants/{move.TenantId}/user/", StringComparison.Ordinal) ||
            !move.NewPublicUrl.EndsWith("/" + move.NewStorageKey, StringComparison.Ordinal))
        {
            return false;
        }

        var directory = key[..(key.LastIndexOf('/', StringComparison.Ordinal) + 1)];
        return directory.EndsWith($"/{move.FileAssetId:N}/", StringComparison.Ordinal)
            && move.NewStorageKey.StartsWith("public/" + directory, StringComparison.Ordinal)
            && IsFileName(move.NewStorageKey.AsSpan("public/".Length + directory.Length));
    }

    private static bool IsFileName(ReadOnlySpan<char> file)
    {
        return !file.IsEmpty && file is not ("." or "..") && file.IndexOfAny("/\\%?#") < 0;
    }

    private static bool TryGetImage(string? value, out Uri? image)
    {
        image = null;
        if (string.IsNullOrWhiteSpace(value)
            || value.Length != value.Trim().Length
            || value.StartsWith("//", StringComparison.Ordinal)
            || value.Contains('\\', StringComparison.Ordinal)
            || value.Any(char.IsControl)
            || !Uri.TryCreate(value, UriKind.RelativeOrAbsolute, out image))
        {
            return false;
        }

        if (image.IsAbsoluteUri)
        {
            return image.Scheme is "https" or "http" && image.UserInfo.Length == 0 && image.Host.Length != 0;
        }

        int suffix = value.AsSpan().IndexOfAny('?', '#');
        var path = Uri.UnescapeDataString(suffix >= 0 ? value[..suffix] : value);
        return path.Trim('/').Length != 0
            && !path.StartsWith("//", StringComparison.Ordinal)
            && !path.Contains('\\', StringComparison.Ordinal)
            && !path.Any(char.IsControl)
            && !path.Split('/').Any(part => part is "." or "..");
    }
}
