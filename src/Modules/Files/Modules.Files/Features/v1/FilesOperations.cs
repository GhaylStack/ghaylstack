using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Idempotency;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Files.Contracts.Authorization;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Contracts.v1.Queries;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Files.Features.v1.ChangeVisibility
{
    public sealed record ChangeVisibilityRequest(Visibility Visibility);

    public static class ChangeFileVisibilityEndpoint
    {
        internal static RouteHandlerBuilder MapChangeFileVisibilityEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPatch("/{id:guid}/visibility",
                static (
                    Guid id,
                    ChangeVisibilityRequest body,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Value(mediator.Send(new ChangeFileVisibilityCommand(id, body.Visibility), cancellationToken)))
                .RequirePermission(FilesPermissions.Upload)
                .DescribeOperation(
                    "ChangeFileVisibility",
                    "Flip a file's visibility (Public ↔ Private)",
                    "Authenticated upload permission gates the HTTP surface; per-file authorization is delegated to the OwnerType's IFileAccessPolicy (uploader-only by default).")
                .Reports<FileAssetDto>(200, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Files.Features.v1.DeleteFile
{
    public static class DeleteFileEndpoint
    {
        internal static RouteHandlerBuilder MapDeleteFileEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapDelete("/{id:guid}",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Empty(mediator.Send(new DeleteFileCommand(id), cancellationToken)))
                .RequirePermission(FilesPermissions.DeleteOwn)
                .DescribeOperation("DeleteFile", "Soft-delete a file; bytes purged after retention window");
    }
}

namespace GhaylStack.Modules.Files.Features.v1.FinalizeUpload
{
    public static class FinalizeUploadEndpoint
    {
        internal static RouteHandlerBuilder MapFinalizeUploadEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/{id:guid}/finalize",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Value(mediator.Send(new FinalizeUploadCommand(id), cancellationToken)))
                .RequireAuthorization()
                .DescribeOperation("FinalizeFileUpload", "Finalize a file upload after the browser PUT completes");
    }
}

namespace GhaylStack.Modules.Files.Features.v1.GetFileDownloadUrl
{
    public static class GetFileDownloadUrlEndpoint
    {
        internal static RouteHandlerBuilder MapGetFileDownloadUrlEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/{id:guid}/url",
                static (Guid id, bool? inline, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Value(mediator.Send(new GetFileDownloadUrlQuery(id, inline ?? false), cancellationToken)))
                .RequireAuthorization()
                .DescribeOperation(
                    "GetFileDownloadUrl",
                    "Mint a short-lived presigned download URL",
                    "Default disposition is attachment (click-to-save). Pass ?inline=true to get an inline disposition for browser preview (PDF viewer, image render, etc.).");
    }
}

namespace GhaylStack.Modules.Files.Features.v1.GetFileMetadata
{
    public static class GetFileMetadataEndpoint
    {
        internal static RouteHandlerBuilder MapGetFileMetadataEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/{id:guid}",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Value(mediator.Send(new GetFileMetadataQuery(id), cancellationToken)))
                .RequireAuthorization()
                .DescribeOperation("GetFileMetadata", "Get FileAsset metadata (plus a public URL if Visibility=Public)");
    }
}

namespace GhaylStack.Modules.Files.Features.v1.ListMyFiles
{
    public static class ListMyFilesEndpoint
    {
        internal static RouteHandlerBuilder MapListMyFilesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/mine",
                static (int? page, int? pageSize, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Value(mediator.Send(new ListMyFilesQuery(page ?? 1, pageSize ?? 20), cancellationToken)))
                .RequirePermission(FilesPermissions.Upload)
                .DescribeOperation("ListMyFiles", "List files uploaded by the current user");
    }
}

namespace GhaylStack.Modules.Files.Features.v1.ListSharedFiles
{
    public static class ListSharedFilesEndpoint
    {
        internal static RouteHandlerBuilder MapListSharedFilesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/shared",
                static (int? page, int? pageSize, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Value(mediator.Send(new ListSharedFilesQuery(page ?? 1, pageSize ?? 20), cancellationToken)))
                .RequirePermission(FilesPermissions.Upload)
                .DescribeOperation("ListSharedFiles", "List Public files in this tenant (the 'Shared' view)");
    }
}

namespace GhaylStack.Modules.Files.Features.v1.ListTrashedFiles
{
    public static class ListTrashedFilesEndpoint
    {
        internal static RouteHandlerBuilder MapListTrashedFilesEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapGet("/trash",
                static (int? pageNumber, int? pageSize, IMediator mediator, CancellationToken cancellationToken) =>
                {
                    var message = new ListTrashedFilesQuery(pageNumber ?? 1, pageSize ?? 20);
                    return HttpReply.Value(mediator.Send(message, cancellationToken));
                })
                .RequirePermission(FilesPermissions.ViewTrash)
                .DescribeOperation("ListTrashedFiles", "List soft-deleted files (admin/trash view)");
    }
}

namespace GhaylStack.Modules.Files.Features.v1.RequestUploadUrl
{
    public static class RequestUploadUrlEndpoint
    {
        internal static RouteHandlerBuilder MapRequestUploadUrlEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/upload-url",
                static (RequestUploadUrlCommand command, IMediator mediator, CancellationToken ct) =>
                    HttpReply.Value(mediator.Send(command, ct)))
                .RequirePermission(FilesPermissions.Upload)
                .WithIdempotency(TimeSpan.FromMinutes(
                    endpoints.ServiceProvider.GetRequiredService<IOptions<FilesOptions>>().Value.UploadUrlTtlMinutes))
                .DescribeOperation("RequestFileUploadUrl", "Mint a presigned PUT URL for a file upload");
    }
}

namespace GhaylStack.Modules.Files.Features.v1.RestoreFile
{
    public static class RestoreFileEndpoint
    {
        internal static RouteHandlerBuilder MapRestoreFileEndpoint(this IEndpointRouteBuilder endpoints) =>
            endpoints.MapPost("/{id:guid}/restore",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Empty(mediator.Send(new RestoreFileCommand(id), cancellationToken)))
                .RequirePermission(FilesPermissions.Restore)
                .DescribeOperation("RestoreFile", "Restore a soft-deleted file from trash (admin)");
    }
}
