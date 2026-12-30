using System.Net;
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

public sealed class RequestUploadUrlCommandHandler(
    FilesDbContext db,
    IStorageService storage,
    FileAccessPolicyRegistry policies,
    IQuotaService quotas,
    ICurrentUser currentUser,
    IOptions<FilesOptions> options) : ICommandHandler<RequestUploadUrlCommand, PresignedUploadResponse>
{
    public async ValueTask<PresignedUploadResponse> Handle(RequestUploadUrlCommand cmd,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        cancellationToken.ThrowIfCancellationRequested();
        var tenant = UploadBoundary.Tenant(db, currentUser);
        var actor = UploadBoundary.Actor(currentUser);
        var configuration = options.Value;
        var category = ValidateCategory(cmd, configuration);
        var policy = policies.Resolve(cmd.OwnerType)
            ?? throw new ForbiddenException($"No file access policy registered for owner type '{cmd.OwnerType}'.")
                .Localized<FilesResources>("Files.NoPolicyForOwnerType", cmd.OwnerType);
        if (!UploadBoundary.Supports(policy, cmd.OwnerType, cmd.Visibility) ||
            !await policy.CanAttachAsync(cmd.OwnerId, actor, cancellationToken).ConfigureAwait(false))
        {
            throw new ForbiddenException("Not allowed to attach files to this owner.")
                .Localized<FilesResources>("Files.NotAllowedToAttach");
        }

        var check = await quotas.CheckAsync(tenant, QuotaResource.StorageBytes, cmd.SizeBytes, cancellationToken)
            .ConfigureAwait(false);
        if (!check.Allowed)
        {
            throw new CustomException($"Storage quota exceeded ({check.CurrentUsage}/{check.Limit} bytes).",
                errors: null, HttpStatusCode.InsufficientStorage)
                .Localized<FilesResources>("Files.StorageQuotaExceeded", check.CurrentUsage, check.Limit);
        }

        var id = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;
        var ttl = TimeSpan.FromMinutes(configuration.UploadUrlTtlMinutes);
        var name = PendingUploadName.ForStorage(cmd.FileName, id);
        var key = UploadPath.Pending(tenant, cmd.OwnerType, id, name, now, cmd.Visibility, category.MaxBytes, cmd.Category);
        var media = UploadPath.MediaType(key);
        var owner = policy.RequiresPrivateFiles ? policy.OwnerType : cmd.OwnerType;
        if (ttl <= TimeSpan.Zero || tenant != UploadBoundary.Tenant(db, currentUser) || actor != UploadBoundary.Actor(currentUser))
        {
            throw UploadBoundary.Denied();
        }

        var file = FileAsset.CreatePending(id, owner, cmd.OwnerId, cmd.FileName, name, media, cmd.SizeBytes, key,
            cmd.Visibility, actor, now.Add(ttl));
        var grant = await storage.GenerateUploadUrlAsync(key, media, category.MaxBytes, ttl, cancellationToken)
            .ConfigureAwait(false);
        db.FileAssets.Add(file);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return new PresignedUploadResponse(id, grant.Url, grant.RequiredHeaders, grant.ExpiresAt);
    }

    private static FileCategoryOptions ValidateCategory(RequestUploadUrlCommand cmd, FilesOptions configuration)
    {
        var category = configuration.Categories.SingleOrDefault(entry =>
            string.Equals(entry.Key, cmd.Category, StringComparison.OrdinalIgnoreCase)).Value;
        if (category is null || string.IsNullOrWhiteSpace(cmd.Category))
        {
            throw new CustomException($"Unknown category '{cmd.Category}'.", errors: null, HttpStatusCode.BadRequest)
                .Localized<FilesResources>("Files.UnknownCategory", cmd.Category);
        }

        var extension = Path.GetExtension(cmd.FileName);
        if (string.IsNullOrWhiteSpace(extension) ||
            !category.AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            throw new CustomException($"Extension '{extension}' not allowed for category '{cmd.Category}'.",
                errors: null, HttpStatusCode.BadRequest)
                .Localized<FilesResources>("Files.ExtensionNotAllowed", extension ?? string.Empty, cmd.Category);
        }

        if (cmd.SizeBytes > category.MaxBytes)
        {
            throw new CustomException($"File exceeds max size of {category.MaxBytes} bytes for category '{cmd.Category}'.",
                errors: null, HttpStatusCode.BadRequest)
                .Localized<FilesResources>("Files.FileExceedsMaxSize", category.MaxBytes, cmd.Category);
        }

        if (cmd.SizeBytes <= 0 || cmd.FileName.Length > 260 || string.IsNullOrWhiteSpace(cmd.OwnerType) ||
            cmd.OwnerType.Length > 64 || string.IsNullOrWhiteSpace(cmd.ContentType) || cmd.ContentType.Length > 128)
        {
            throw new CustomException("Invalid upload metadata.", errors: null, HttpStatusCode.BadRequest);
        }

        return category;
    }
}
