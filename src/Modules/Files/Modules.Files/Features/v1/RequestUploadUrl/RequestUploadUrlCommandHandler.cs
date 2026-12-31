using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Localization;
using GhaylStack.Modules.Files.Services;
using GhaylStack.Modules.Files.Services.Uploads;
using Mediator;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Files.Features.v1.RequestUploadUrl;

/// <summary>
/// Issues a staging grant and persists the pending file before returning upload instructions.
/// </summary>
public sealed class RequestUploadUrlCommandHandler(
    FilesDbContext db,
    IStorageService storage,
    FileAccessPolicyRegistry policies,
    IQuotaService quotas,
    ICurrentUser currentUser,
    IOptions<FilesOptions> options)
    : ICommandHandler<RequestUploadUrlCommand, PresignedUploadResponse>
{
    /// <inheritdoc />
    public async ValueTask<PresignedUploadResponse> Handle(
        RequestUploadUrlCommand cmd,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        cancellationToken.ThrowIfCancellationRequested();

        var tenant = UploadBoundary.Tenant(db, currentUser);
        var actor = UploadBoundary.Actor(currentUser);
        var settings = options.Value;
        var category = ValidateDeclaration(cmd, settings);

        var policy = policies.Resolve(cmd.OwnerType)
            ?? throw new ForbiddenException($"No file access policy registered for owner type '{cmd.OwnerType}'.")
                .Localized<FilesResources>("Files.NoPolicyForOwnerType", cmd.OwnerType);

        if (!UploadBoundary.Supports(policy, cmd.OwnerType, cmd.Visibility) ||
            !await policy.CanAttachAsync(cmd.OwnerId, actor, cancellationToken).ConfigureAwait(false))
        {
            throw new ForbiddenException("Not allowed to attach files to this owner.")
                .Localized<FilesResources>("Files.NotAllowedToAttach");
        }

        var preview = await quotas.CheckAsync(tenant, QuotaResource.StorageBytes, cmd.SizeBytes, cancellationToken)
            .ConfigureAwait(false);
        if (!preview.Allowed)
        {
            throw new CustomException(
                $"Storage quota exceeded ({preview.CurrentUsage}/{preview.Limit} bytes).",
                errors: null,
                statusCode: HttpStatusCode.InsufficientStorage)
                .Localized<FilesResources>("Files.StorageQuotaExceeded", preview.CurrentUsage, preview.Limit);
        }

        var id = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;
        var lifetime = TimeSpan.FromMinutes(settings.UploadUrlTtlMinutes);
        var leaf = PendingUploadName.ForStorage(cmd.FileName, id);
        var key = UploadPath.Pending(tenant, cmd.OwnerType, id, leaf, now, cmd.Visibility, category.MaxBytes, cmd.Category);
        var mediaType = UploadPath.MediaType(key);
        var storedOwner = policy.RequiresPrivateFiles ? policy.OwnerType : cmd.OwnerType;

        RecheckForSigning(lifetime, tenant, actor);

        var pending = FileAsset.CreatePending(
            id: id,
            ownerType: storedOwner,
            ownerId: cmd.OwnerId,
            originalFileName: cmd.FileName,
            sanitizedFileName: leaf,
            contentType: mediaType,
            declaredSizeBytes: cmd.SizeBytes,
            storageKey: key,
            visibility: cmd.Visibility,
            createdByUserId: actor,
            uploadDeadline: now + lifetime);

        // Hold the selected category across awaits, reading its current maximum at each use.
        var grant = await storage.GenerateUploadUrlAsync(key, mediaType, category.MaxBytes, lifetime, cancellationToken)
            .ConfigureAwait(false);

        db.FileAssets.Add(pending);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return new PresignedUploadResponse(id, grant.Url, grant.RequiredHeaders, grant.ExpiresAt);
    }

    private static FileCategoryOptions ValidateDeclaration(RequestUploadUrlCommand cmd, FilesOptions settings)
    {
        var submitted = cmd.Category;
        if (string.IsNullOrWhiteSpace(submitted) ||
            !settings.Categories.TryGetValue(submitted, out var category) ||
            category is null)
        {
            throw BadRequest($"Unknown category '{submitted}'.")
                .Localized<FilesResources>("Files.UnknownCategory", submitted);
        }

        var extension = Path.GetExtension(cmd.FileName) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(extension) ||
            !category.AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            throw BadRequest($"Extension '{extension}' not allowed for category '{submitted}'.")
                .Localized<FilesResources>("Files.ExtensionNotAllowed", extension, submitted);
        }

        var maximum = category.MaxBytes;
        if (cmd.SizeBytes > maximum)
        {
            throw BadRequest($"File exceeds max size of {maximum} bytes for category '{submitted}'.")
                .Localized<FilesResources>("Files.FileExceedsMaxSize", maximum, submitted);
        }

        if (cmd.SizeBytes <= 0 ||
            cmd.FileName.Length > 260 ||
            string.IsNullOrWhiteSpace(cmd.OwnerType) || cmd.OwnerType.Length > 64 ||
            string.IsNullOrWhiteSpace(cmd.ContentType) || cmd.ContentType.Length > 128)
        {
            throw BadRequest("Invalid upload metadata.");
        }

        return category;
    }

    private static CustomException BadRequest(string message) =>
        new(message, errors: null, statusCode: HttpStatusCode.BadRequest);

    private void RecheckForSigning(TimeSpan lifetime, string tenant, string actor)
    {
        // Validate in order so an unusable lifetime or changed tenant stops further identity reads.
        if (lifetime <= TimeSpan.Zero ||
            !string.Equals(tenant, UploadBoundary.Tenant(db, currentUser), StringComparison.Ordinal) ||
            !string.Equals(actor, UploadBoundary.Actor(currentUser), StringComparison.Ordinal))
        {
            throw UploadBoundary.Denied();
        }
    }
}
