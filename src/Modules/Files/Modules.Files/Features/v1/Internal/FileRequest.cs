using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Localization;
using GhaylStack.Modules.Files.Services;

namespace GhaylStack.Modules.Files.Features.v1.Internal;

internal sealed record FileRequest(string Tenant, string Actor)
{
    internal static FileRequest Capture(FilesDbContext db, ICurrentUser user)
    {
        var tenant = db.TenantInfo?.Id;
        var actor = user.IsAuthenticated() ? user.GetUserId() : Guid.Empty;
        if (actor == Guid.Empty || string.IsNullOrWhiteSpace(tenant) || user.GetTenant() != tenant)
        {
            throw Missing();
        }

        return new FileRequest(tenant, actor.ToString("D"));
    }

    internal void Recheck(FilesDbContext db, ICurrentUser user)
    {
        if (Capture(db, user) != this)
        {
            throw Missing();
        }
    }

    internal static IFileAccessPolicy? Resolve(FileAccessPolicyRegistry policies, FileAsset file)
    {
        var policy = policies.Resolve(file.OwnerType);
        return policy is not null && file.OwnerType.Equals(policy.OwnerType, StringComparison.OrdinalIgnoreCase)
            ? policy : null;
    }

    internal static FileAccessContext Context(FileAsset file) =>
        new(file.Id, file.OwnerType, file.OwnerId, file.CreatedByUserId, (int)file.Visibility);

    internal static void RequireCleanContext(FilesDbContext db)
    {
        if (db.ChangeTracker.HasChanges())
        {
            throw new InvalidOperationException("The file operation requires a context without pending changes.");
        }
    }

    internal static CustomException Missing() =>
        new NotFoundException("file not found").Localized<FilesResources>("Files.FileNotFound");
}
