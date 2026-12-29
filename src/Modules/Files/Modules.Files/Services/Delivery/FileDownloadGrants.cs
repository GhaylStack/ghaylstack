using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.v1.DTOs;
using GhaylStack.Modules.Files.Contracts.v1.Queries;
using GhaylStack.Modules.Files.Data;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Files.Services.Delivery;

/// <summary>Issue short-lived first-party download URLs for currently authorized Files requests.</summary>
public sealed class FileDownloadGrants
{
    private readonly FileGrantCodec _codec;
    private readonly TimeProvider _clock;
    private readonly TenantAccessWindow _access;
    private readonly IMultiTenantContextAccessor<AppTenantInfo> _tenants;
    private readonly IFileGrantIdentity? _identity;

    internal FileDownloadGrants(FileGrantCodec codec, TimeProvider clock,
        IMultiTenantContextAccessor<AppTenantInfo> tenants, IFileGrantIdentity? identity, TenantAccessWindow access)
    {
        _codec = codec;
        _clock = clock;
        _access = access;
        _tenants = tenants;
        _identity = identity;
    }

    internal async Task<PresignedDownloadResponse?> IssueAsync(FilesDbContext db, FileAccessPolicyRegistry policies,
        ICurrentUser user, GetFileDownloadUrlQuery query, int lifetimeMinutes, CancellationToken token)
    {
        var now = _clock.GetUtcNow();
        if (_identity is null || lifetimeMinutes <= 0 || query.FileAssetId == Guid.Empty ||
            _tenants.MultiTenantContext.TenantInfo is not { IsActive: true } tenant ||
            string.IsNullOrWhiteSpace(tenant.Id) || tenant.Id != db.TenantInfo?.Id || !_access.Allows(tenant, now.UtcDateTime))
        {
            return null;
        }

        var tenantEnd = _access.TicketDeadline(tenant);
        var deadline = now.AddMinutes(lifetimeMinutes);
        var subject = FileGrantClaims.Capture(user, tenant.Id, tenantEnd < deadline ? tenantEnd : deadline, now);
        if (subject is null || !FileGrantClaims.Matches(
            await _identity.ValidateAsync(subject, token).ConfigureAwait(false), subject))
        {
            return null;
        }

        return await db.Database.CreateExecutionStrategy().ExecuteAsync(async ct =>
        {
            var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using var lifetime = transaction.ConfigureAwait(false);
            var asset = await ManagedFileReader.CurrentRow(db, query.FileAssetId, tenant.Id)
                .SingleOrDefaultAsync(ct).ConfigureAwait(false);
            if (asset is null || ManagedFilePath.ForGrant(asset.StorageKey) is not { } path ||
                path.FileId != query.FileAssetId || path.TenantId != tenant.Id ||
                !await ManagedFileReader.CanReadAsync(asset, path, policies, subject.SubjectId, ct).ConfigureAwait(false) ||
                _tenants.MultiTenantContext.TenantInfo?.Id != tenant.Id)
            {
                return null;
            }

            var grant = new FileGrant(subject, path.Key, FileGrant.Version(asset), query.Inline);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return _codec.Issue(grant);
        }, token).ConfigureAwait(false);
    }
}
