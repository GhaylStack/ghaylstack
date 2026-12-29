using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Storage.Services;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Contracts.v1.Queries;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Localization;
using GhaylStack.Modules.Files.Services;
using GhaylStack.Modules.Files.Services.Delivery;
using Mediator;
using Microsoft.Extensions.Options;

namespace GhaylStack.Modules.Files.Features.v1.GetFileDownloadUrl;

public sealed class GetFileDownloadUrlQueryHandler(
    FilesDbContext db,
    IStorageService storage,
    FileAccessPolicyRegistry policies,
    ICurrentUser currentUser,
    IOptions<FilesOptions> options,
    FileDownloadGrants? grants = null) : IQueryHandler<GetFileDownloadUrlQuery, PresignedDownloadResponse>
{
    public async ValueTask<PresignedDownloadResponse> Handle(GetFileDownloadUrlQuery q, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(q);
        cancellationToken.ThrowIfCancellationRequested();

        // Keep the existing constructor inputs for callers. An origin URL cannot enforce revocation.
        if (storage is not null && grants is not null)
        {
            var result = await grants.IssueAsync(db, policies, currentUser, q, options.Value.DownloadUrlTtlMinutes,
                cancellationToken).ConfigureAwait(false);
            if (result is not null)
            {
                return result;
            }
        }

        throw new NotFoundException("File not found.").Localized<FilesResources>("Files.FileNotFound");
    }
}
