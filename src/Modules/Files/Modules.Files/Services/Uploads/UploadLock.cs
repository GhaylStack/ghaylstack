using GhaylStack.Framework.Persistence;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Domain;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Files.Services.Uploads;

internal static class UploadLock
{
    internal static IQueryable<FileAsset> Rows(FilesDbContext db, string tenant, Guid id, bool includeDeleted)
    {
        IQueryable<FileAsset> rows = db.Database.ProviderName switch
        {
            "Npgsql.EntityFrameworkCore.PostgreSQL" => db.FileAssets.FromSql($"""
                SELECT * FROM "files"."FileAssets"
                WHERE "Id" = {id} AND "TenantId" = {tenant}
                FOR UPDATE
                """),
            "Microsoft.EntityFrameworkCore.Sqlite" => db.FileAssets.Where(file => file.Id == id),
            _ => throw UploadBoundary.Unverified()
        };

        return includeDeleted ? rows.IgnoreQueryFilters([QueryFilters.SoftDelete]) : rows;
    }

    internal static async Task<FileAsset?> CurrentAsync(FilesDbContext db, string tenant, Guid id, CancellationToken token)
    {
        foreach (var entry in db.ChangeTracker.Entries<FileAsset>().Where(entry => entry.Entity.Id == id).ToArray())
        {
            if (entry.State != EntityState.Unchanged)
            {
                throw UploadBoundary.Unverified();
            }

            entry.State = EntityState.Detached;
        }

        return await Rows(db, tenant, id, includeDeleted: false).AsTracking()
            .SingleOrDefaultAsync(token).ConfigureAwait(false);
    }
}
