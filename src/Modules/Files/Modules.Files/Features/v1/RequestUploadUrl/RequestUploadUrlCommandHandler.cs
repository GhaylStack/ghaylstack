#nullable enable

using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Quota;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Localization;
using GhaylStack.Modules.Files.Services;
using GhaylStack.Modules.Files.Services.Uploads;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Files.Features.v1.RequestUploadUrl;

public sealed class RequestUploadUrlCommandHandler(
    FilesDbContext db,
    IStorageService storage,
    FileAccessPolicyRegistry policies,
    IQuotaService quotas,
    ICurrentUser currentUser,
    IOptions<FilesOptions> options)
    : Mediator.ICommandHandler<RequestUploadUrlCommand, PresignedUploadResponse>
{
    // Keep the selected objects so later reads see changes to their settings.
    private readonly record struct Declaration(
        RequestUploadUrlCommand Request,
        string Tenant,
        string Actor,
        FilesOptions Settings,
        FileCategoryOptions Category);

    private readonly record struct Admission(Declaration Declaration, IFileAccessPolicy Policy);

    public async ValueTask<PresignedUploadResponse> Handle(
        RequestUploadUrlCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        cancellationToken.ThrowIfCancellationRequested();

        var declaration = ReviewDeclaration(cmd);
        var policy = await AuthorizeAttachmentAsync(cmd, declaration.Actor, cancellationToken);
        await CheckCapacityAsync(declaration.Tenant, cmd.SizeBytes, cancellationToken);

        var admission = new Admission(declaration, policy);
        return await IssueGrantAsync(admission, cancellationToken);
    }

    private Declaration ReviewDeclaration(RequestUploadUrlCommand cmd)
    {
        var tenant = UploadBoundary.Tenant(db, currentUser);
        var actor = UploadBoundary.Actor(currentUser);
        var settings = options.Value;
        var categories = settings.Categories;

        if (string.IsNullOrWhiteSpace(cmd.Category) ||
            !categories.TryGetValue(cmd.Category, out var category) || category is null)
        {
            throw BadRequest($"Unknown category '{cmd.Category}'.")
                .Localized<FilesResources>("Files.UnknownCategory", cmd.Category!);
        }

        var extension = System.IO.Path.GetExtension(cmd.FileName) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(extension) ||
            !category.AllowedExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
        {
            throw BadRequest($"Extension '{extension}' not allowed for category '{cmd.Category}'.")
                .Localized<FilesResources>("Files.ExtensionNotAllowed", extension, cmd.Category);
        }

        var maximum = category.MaxBytes;
        if (cmd.SizeBytes > maximum)
        {
            throw BadRequest($"File exceeds max size of {maximum} bytes for category '{cmd.Category}'.")
                .Localized<FilesResources>("Files.FileExceedsMaxSize", maximum, cmd.Category);
        }

        if (cmd.SizeBytes <= 0 || cmd.FileName.Length > 260 ||
            string.IsNullOrWhiteSpace(cmd.OwnerType) || cmd.OwnerType.Length > 64 ||
            string.IsNullOrWhiteSpace(cmd.ContentType) || cmd.ContentType.Length > 128)
        {
            throw BadRequest("Invalid upload metadata.");
        }

        return new Declaration(cmd, tenant, actor, settings, category);
    }

    private static CustomException BadRequest(string message) =>
        new(message, [], HttpStatusCode.BadRequest);

    private async ValueTask<IFileAccessPolicy> AuthorizeAttachmentAsync(
        RequestUploadUrlCommand cmd, string actor, CancellationToken cancellationToken)
    {
        var policy = policies.Resolve(cmd.OwnerType)
            ?? throw new ForbiddenException($"No file access policy registered for owner type '{cmd.OwnerType}'.")
                .Localized<FilesResources>("Files.NoPolicyForOwnerType", cmd.OwnerType);

        if (!UploadBoundary.Supports(policy, cmd.OwnerType, cmd.Visibility) ||
            !await policy.CanAttachAsync(cmd.OwnerId, actor, cancellationToken))
        {
            throw new ForbiddenException("Not allowed to attach files to this owner.")
                .Localized<FilesResources>("Files.NotAllowedToAttach");
        }

        return policy;
    }

    private async ValueTask CheckCapacityAsync(string tenant, long bytes, CancellationToken cancellationToken)
    {
        var preview = await quotas.CheckAsync(tenant, QuotaResource.StorageBytes, bytes, cancellationToken);
        if (!preview.Allowed)
        {
            throw new CustomException(
                $"Storage quota exceeded ({preview.CurrentUsage}/{preview.Limit} bytes).",
                [], HttpStatusCode.InsufficientStorage)
                .Localized<FilesResources>("Files.StorageQuotaExceeded", preview.CurrentUsage, preview.Limit);
        }
    }

    private async ValueTask<PresignedUploadResponse> IssueGrantAsync(
        Admission admission, CancellationToken cancellationToken)
    {
        var (cmd, tenant, actor, settings, category) = admission.Declaration;
        var policy = admission.Policy;
        var id = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;
        var ttl = TimeSpan.FromMinutes(settings.UploadUrlTtlMinutes);
        var leaf = PendingUploadName.ForStorage(cmd.FileName, id);
        var key = UploadPath.Pending(
            tenant, cmd.OwnerType, id, leaf, now, cmd.Visibility, category.MaxBytes, cmd.Category);
        var mediaType = UploadPath.MediaType(key);
        var owner = policy.RequiresPrivateFiles ? policy.OwnerType : cmd.OwnerType;

        if (ttl <= TimeSpan.Zero ||
            UploadBoundary.Tenant(db, currentUser) != tenant ||
            UploadBoundary.Actor(currentUser) != actor)
        {
            throw UploadBoundary.Denied();
        }

        var asset = FileAsset.CreatePending(
            id, owner, cmd.OwnerId, cmd.FileName, leaf, mediaType, cmd.SizeBytes,
            key, cmd.Visibility, actor, now + ttl);

        var grant = await storage.GenerateUploadUrlAsync(
            key, mediaType, category.MaxBytes, ttl, cancellationToken);

        // Signing must finish before tracking, and saving before reading the grant.
        db.FileAssets.Add(asset);
        await db.SaveChangesAsync(cancellationToken);

        return new PresignedUploadResponse(id, grant.Url, grant.RequiredHeaders, grant.ExpiresAt);
    }
}
