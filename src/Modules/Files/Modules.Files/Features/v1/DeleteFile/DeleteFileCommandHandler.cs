using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Features.v1.Internal;
using GhaylStack.Modules.Files.Localization;
using GhaylStack.Modules.Files.Services;
using GhaylStack.Modules.Files.Services.Uploads;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Files.Features.v1.DeleteFile;

public sealed class DeleteFileCommandHandler(
    FilesDbContext db,
    FileAccessPolicyRegistry policies,
    ICurrentUser currentUser) : ICommandHandler<DeleteFileCommand, Unit>
{
    public async ValueTask<Unit> Handle(DeleteFileCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);
        cancellationToken.ThrowIfCancellationRequested();
        var caller = FileRequest.Capture(db, currentUser);
        await db.Database.CreateExecutionStrategy()
            .ExecuteAsync(token => DeleteAsync(cmd.FileAssetId, caller, token), cancellationToken)
            .ConfigureAwait(false);
        return Unit.Value;
    }

    private async Task DeleteAsync(Guid id, FileRequest caller, CancellationToken token)
    {
        caller.Recheck(db, currentUser);
        var transaction = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
        await using var lifetime = transaction.ConfigureAwait(false);
        var file = await UploadLock.CurrentAsync(db, caller.Tenant, id, token).ConfigureAwait(false)
            ?? throw FileRequest.Missing();
        try
        {
            caller.Recheck(db, currentUser);
            if (file.IsDeleted || file.DeletedOnUtc.HasValue ||
                db.Entry(file).Property<string>("TenantId").CurrentValue != caller.Tenant)
            {
                throw FileRequest.Missing();
            }

            var policy = FileRequest.Resolve(policies, file) ??
                throw new ForbiddenException("no policy").Localized<FilesResources>("Files.NoAccessPolicy");
            if (!await policy.CanDeleteAsync(FileRequest.Context(file), caller.Actor, token).ConfigureAwait(false))
            {
                throw new ForbiddenException("not allowed to delete this file")
                    .Localized<FilesResources>("Files.NotAllowedToDelete");
            }

            token.ThrowIfCancellationRequested();
            caller.Recheck(db, currentUser);
            FileRequest.RequireCleanContext(db);
            db.FileAssets.Remove(file);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            await VerifyRetentionAsync(file, caller.Tenant, token).ConfigureAwait(false);
            caller.Recheck(db, currentUser);
            await transaction.CommitAsync(token).ConfigureAwait(false);
        }
        finally
        {
            db.Entry(file).State = EntityState.Detached;
        }
    }

    private async Task VerifyRetentionAsync(FileAsset file, string tenant, CancellationToken token)
    {
        // A missing or misconfigured soft-delete interceptor must roll back a physical DELETE.
        var retained = await db.FileAssets.IgnoreQueryFilters([QueryFilters.SoftDelete]).AsNoTracking()
            .AnyAsync(row => row.Id == file.Id && EF.Property<string>(row, "TenantId") == tenant &&
                row.IsDeleted && row.DeletedOnUtc != null && row.StorageKey == file.StorageKey, token)
            .ConfigureAwait(false);
        if (!retained)
        {
            throw new InvalidOperationException("The file deletion could not be verified as recoverable.");
        }
    }
}
