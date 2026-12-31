using System;
using System.Collections.Generic;
using System.IO;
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
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Files.Features.v1.RequestUploadUrl;

/// <summary>Issues a staging grant and saves its pending file before returning upload instructions.</summary>
/// <param name="db">Tenant-scoped file context.</param>
/// <param name="storage">Provider that signs the staging key.</param>
/// <param name="policies">Owner-specific attachment policies.</param>
/// <param name="quotas">Storage capacity preview service.</param>
/// <param name="currentUser">Source of the tenant and actor for both identity checks.</param>
/// <param name="options">File categories and grant lifetime.</param>
public sealed class RequestUploadUrlCommandHandler(
    FilesDbContext db,
    IStorageService storage,
    FileAccessPolicyRegistry policies,
    IQuotaService quotas,
    ICurrentUser currentUser,
    IOptions<FilesOptions> options)
    : Mediator.ICommandHandler<RequestUploadUrlCommand, PresignedUploadResponse>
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
        var category = ValidateMetadata(cmd, settings);

        var policy = policies.Resolve(cmd.OwnerType) ?? throw NoPolicyForOwnerType(cmd.OwnerType);
        if (!UploadBoundary.Supports(policy, cmd.OwnerType, cmd.Visibility)
            || !await policy.CanAttachAsync(cmd.OwnerId, actor, cancellationToken).ConfigureAwait(false))
        {
            throw NotAllowedToAttach();
        }

        var capacity = await quotas.CheckAsync(
            tenant, QuotaResource.StorageBytes, cmd.SizeBytes, cancellationToken).ConfigureAwait(false);
        if (!capacity.Allowed)
        {
            throw StorageQuotaExceeded(capacity.CurrentUsage, capacity.Limit);
        }

        var id = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;
        var lifetime = TimeSpan.FromMinutes(settings.UploadUrlTtlMinutes);
        var leaf = PendingUploadName.ForStorage(cmd.FileName, id);
        var key = UploadPath.Pending(
            tenant, cmd.OwnerType, id, leaf, now, cmd.Visibility, category.MaxBytes, cmd.Category);
        var mediaType = UploadPath.MediaType(key);
        var storedOwner = policy.RequiresPrivateFiles ? policy.OwnerType : cmd.OwnerType;

        // Identity can change while the policy and quota checks are in flight.
        if (lifetime <= TimeSpan.Zero
            || !string.Equals(tenant, UploadBoundary.Tenant(db, currentUser), StringComparison.Ordinal)
            || !string.Equals(actor, UploadBoundary.Actor(currentUser), StringComparison.Ordinal))
        {
            throw UploadBoundary.Denied();
        }

        var pending = FileAsset.CreatePending(
            id,
            storedOwner,
            cmd.OwnerId,
            cmd.FileName,
            leaf,
            mediaType,
            cmd.SizeBytes,
            key,
            cmd.Visibility,
            actor,
            now + lifetime);

        var grant = await storage.GenerateUploadUrlAsync(
            key, mediaType, category.MaxBytes, lifetime, cancellationToken).ConfigureAwait(false);

        db.FileAssets.Add(pending);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return new PresignedUploadResponse(id, grant.Url, grant.RequiredHeaders, grant.ExpiresAt);
    }

    private static FileCategoryOptions ValidateMetadata(RequestUploadUrlCommand cmd, FilesOptions settings)
    {
        // Configuration must be available even for a blank submitted category.
        var categories = settings.Categories;
        if (string.IsNullOrWhiteSpace(cmd.Category)
            || !categories.TryGetValue(cmd.Category, out var category)
            || category is null)
        {
            throw UnknownCategory(cmd.Category);
        }

        var extension = Path.GetExtension(cmd.FileName.AsSpan());
        if (extension.IsWhiteSpace() || !AllowsExtension(category.AllowedExtensions, extension))
        {
            throw ExtensionNotAllowed(extension.ToString(), cmd.Category);
        }

        var maximum = category.MaxBytes;
        if (cmd.SizeBytes > maximum)
        {
            throw FileExceedsMaxSize(maximum, cmd.Category);
        }

        if (cmd.SizeBytes <= 0
            || cmd.FileName.Length > 260
            || string.IsNullOrWhiteSpace(cmd.OwnerType)
            || cmd.OwnerType.Length > 64
            || string.IsNullOrWhiteSpace(cmd.ContentType)
            || cmd.ContentType.Length > 128)
        {
            throw InvalidMetadata();
        }

        return category;
    }

    private static bool AllowsExtension(List<string> source, ReadOnlySpan<char> extension)
    {
        ArgumentNullException.ThrowIfNull(source);
        foreach (var allowed in source)
        {
            if (extension.Equals(allowed.AsSpan(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static CustomException BadRequest(string message) =>
        new(message, (IEnumerable<string>?)null, HttpStatusCode.BadRequest);

    private static CustomException UnknownCategory(string category) =>
        BadRequest($"Unknown category '{category}'.")
            .Localized<FilesResources>("Files.UnknownCategory", category);

    private static CustomException ExtensionNotAllowed(string extension, string category) =>
        BadRequest($"Extension '{extension}' not allowed for category '{category}'.")
            .Localized<FilesResources>("Files.ExtensionNotAllowed", extension, category);

    private static CustomException FileExceedsMaxSize(long maximum, string category) =>
        BadRequest($"File exceeds max size of {maximum} bytes for category '{category}'.")
            .Localized<FilesResources>("Files.FileExceedsMaxSize", maximum, category);

    private static CustomException InvalidMetadata() =>
        BadRequest("Invalid upload metadata.");

    private static CustomException NoPolicyForOwnerType(string owner) =>
        new ForbiddenException($"No file access policy registered for owner type '{owner}'.")
            .Localized<FilesResources>("Files.NoPolicyForOwnerType", owner);

    private static CustomException NotAllowedToAttach() =>
        new ForbiddenException("Not allowed to attach files to this owner.")
            .Localized<FilesResources>("Files.NotAllowedToAttach");

    private static CustomException StorageQuotaExceeded(long usage, long limit) =>
        new CustomException(
            $"Storage quota exceeded ({usage}/{limit} bytes).",
            (IEnumerable<string>?)null,
            HttpStatusCode.InsufficientStorage)
            .Localized<FilesResources>("Files.StorageQuotaExceeded", usage, limit);
}
