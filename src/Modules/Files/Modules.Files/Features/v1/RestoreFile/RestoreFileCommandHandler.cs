using System;
using System.Threading;
using System.Threading.Tasks;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Files.Contracts.v1.Commands;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using GhaylStack.Modules.Files.Localization;
using GhaylStack.Modules.Files.Services;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Files.Features.v1.RestoreFile;

public sealed class RestoreFileCommandHandler(
    FilesDbContext db,
    FileAccessPolicyRegistry? policies = null,
    ICurrentUser? caller = null) : ICommandHandler<RestoreFileCommand, Unit>
{
    public async ValueTask<Unit> Handle(RestoreFileCommand cmd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cmd);

        var file = await db.FileAssets
            .IgnoreQueryFilters([QueryFilters.SoftDelete])
            .SingleOrDefaultAsync(asset => asset.Id == cmd.FileAssetId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new NotFoundException("file not found").Localized<FilesResources>("Files.FileNotFound");

        // The owner must authorize even a repeat request for an already restored file.
        await AuthorizeRestoreAsync(file, cancellationToken).ConfigureAwait(false);
        await RestoreIfDeletedAsync(file, cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }

    private async ValueTask AuthorizeRestoreAsync(FileAsset file, CancellationToken cancellationToken)
    {
        if (policies?.Resolve(file.OwnerType) is not { RequiresPrivateFiles: true } policy)
        {
            return;
        }

        var actor = caller?.GetUserId() ?? throw new ForbiddenException();
        var allowed = await policy.CanAttachAsync(file.OwnerId, actor.ToString("D"), cancellationToken)
            .ConfigureAwait(false);
        if (!allowed)
        {
            throw new ForbiddenException();
        }
    }

    private Task RestoreIfDeletedAsync(FileAsset file, CancellationToken cancellationToken)
    {
        if (!file.IsDeleted)
        {
            return Task.CompletedTask;
        }

        file.Restore();
        return db.SaveChangesAsync(cancellationToken);
    }
}
