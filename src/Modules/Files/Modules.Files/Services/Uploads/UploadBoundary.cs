using System.Net;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Localization;

namespace GhaylStack.Modules.Files.Services.Uploads;

internal static class UploadBoundary
{
    internal static string Tenant(FilesDbContext db, ICurrentUser user)
    {
        var tenant = user.GetTenant();
        if (string.IsNullOrWhiteSpace(tenant) || tenant != db.TenantInfo?.Id ||
            tenant[^1] == '.' || tenant.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-')))
        {
            throw new UnauthorizedException("invalid tenant").Localized("Error.InvalidTenant");
        }

        return tenant;
    }

    internal static string Actor(ICurrentUser user)
    {
        var actor = user.GetUserId();
        if (!user.IsAuthenticated() || actor == Guid.Empty)
        {
            throw new UnauthorizedException("no current user").Localized("Error.NoCurrentUser");
        }

        return actor.ToString("D");
    }

    internal static bool Supports(IFileAccessPolicy? policy, string owner, Visibility visibility)
    {
        if (policy is null || !string.Equals(policy.OwnerType, owner, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return visibility switch
        {
            Visibility.Private => true,
            Visibility.Public => !policy.RequiresPrivateFiles &&
                (owner.Equals("MyFiles", StringComparison.OrdinalIgnoreCase) ||
                 owner.Equals("Product", StringComparison.OrdinalIgnoreCase) ||
                 owner.Equals("User", StringComparison.OrdinalIgnoreCase)),
            _ => false
        };
    }

    internal static CustomException Denied() =>
        new ForbiddenException("Unauthorized access.").Localized("Error.ForbiddenAccess");

    internal static CustomException Missing() =>
        new NotFoundException("file not found").Localized<FilesResources>("Files.FileNotFound");

    internal static CustomException NoObject() =>
        new CustomException("upload not received", errors: null, HttpStatusCode.Conflict)
            .Localized<FilesResources>("Files.UploadNotReceived");

    internal static CustomException TypeMismatch() =>
        new CustomException("uploaded content-type mismatch", errors: null, HttpStatusCode.BadRequest)
            .Localized<FilesResources>("Files.ContentTypeMismatch");

    internal static CustomException Oversize(long actual, long limit) =>
        new CustomException($"uploaded size ({actual}) exceeds declared ({limit})", errors: null, HttpStatusCode.BadRequest)
            .Localized<FilesResources>("Files.UploadedSizeExceedsDeclared", actual, limit);

    internal static CustomException Unverified() =>
        new("The protected upload could not be verified.", errors: null, HttpStatusCode.ServiceUnavailable);
}
