using Asp.Versioning;
using FluentValidation;
using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Files.Authorization;
using GhaylStack.Modules.Files.Contracts;
using GhaylStack.Modules.Files.Contracts.Authorization;
using GhaylStack.Modules.Files.Data;
using GhaylStack.Modules.Files.Features.v1.ChangeVisibility;
using GhaylStack.Modules.Files.Features.v1.DeleteFile;
using GhaylStack.Modules.Files.Features.v1.FinalizeUpload;
using GhaylStack.Modules.Files.Features.v1.GetFileDownloadUrl;
using GhaylStack.Modules.Files.Features.v1.GetFileMetadata;
using GhaylStack.Modules.Files.Features.v1.ListMyFiles;
using GhaylStack.Modules.Files.Features.v1.ListSharedFiles;
using GhaylStack.Modules.Files.Features.v1.ListTrashedFiles;
using GhaylStack.Modules.Files.Features.v1.RequestUploadUrl;
using GhaylStack.Modules.Files.Features.v1.RestoreFile;
using GhaylStack.Modules.Files.Jobs;
using GhaylStack.Modules.Files.Jobs.Cleanup;
using GhaylStack.Modules.Files.Services;
using GhaylStack.Modules.Files.Services.Scanning;
using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

[assembly: GhaylModule(typeof(GhaylStack.Modules.Files.FilesModule), 350)]

namespace GhaylStack.Modules.Files;

/// <summary>
/// Files module: presigned-URL file lifecycle (upload, finalize, serve, delete) shared across the
/// kit's owning features (Catalog product images, Ticket attachments, My Files, avatars, tenant
/// logos). Module order 350 places it between Auditing (300) and Webhooks (400); owning modules
/// (Catalog=600, Tickets=700) load later and register their <see cref="IFileAccessPolicy"/>
/// implementations during their own ConfigureServices.
/// </summary>
public sealed class FilesModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        PermissionConstants.Register(FilesPermissions.All);

        builder.Services.Configure<FilesOptions>(builder.Configuration.GetSection("Files"));
        builder.Services.AddGhaylDbContext<FilesDbContext>();
        builder.Services.AddScoped<IDbInitializer, FilesDbInitializer>();

        builder.Services.AddScoped<FileAccessPolicyRegistry>();
        builder.Services.AddScoped<FileStorageRelocator>();
        builder.Services.AddOptions<UploadCleanupOptions>().Bind(builder.Configuration.GetSection("Files:UploadCleanup"));
        builder.Services.TryAddScoped<IUploadCleanupEvidence, CompletedUploadEvidence>();
        builder.Services.AddTransient<MigrateLegacyPublicFileKeysJob>();
        // DeleteSupersededObjectHandler: durable removal of objects left behind by a storage move.
        builder.Services.AddIntegrationEventHandlers(typeof(FilesModule).Assembly);
        builder.Services.AddFileScanning(builder.Configuration, builder.Environment);
        builder.Services.AddValidatorsFromAssembly(typeof(FilesModule).Assembly);

        // Default uploader-only policies for the built-in OwnerTypes. Owning modules register their
        // own policies for additional OwnerTypes via services.AddFileAccessPolicy<TPolicy>().
        builder.Services.AddScoped<IFileAccessPolicy>(_ => new DefaultUploaderOnlyPolicy("MyFiles"));
        builder.Services.AddScoped<IFileAccessPolicy>(_ => new DefaultUploaderOnlyPolicy("User"));

        builder.Services.AddHealthChecks().AddDbContextCheck<FilesDbContext>(
            name: "db:files",
            failureStatus: HealthStatus.Unhealthy);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var versionSet = endpoints.NewApiVersionSet()
            .HasApiVersion(new ApiVersion(1))
            .ReportApiVersions()
            .Build();

        var group = endpoints.MapGroup("api/v{version:apiVersion}/files")
            .WithTags("Files")
            .WithApiVersionSet(versionSet)
            .RequireAuthorization();

        // Literal routes first so they win over the /{id:guid} catch-all (matches the Catalog
        // pattern for /trash etc.).
        group.MapRequestUploadUrlEndpoint();         // POST  /upload-url
        group.MapListMyFilesEndpoint();              // GET   /mine
        group.MapListSharedFilesEndpoint();          // GET   /shared
        group.MapListTrashedFilesEndpoint();         // GET   /trash
        group.MapRestoreFileEndpoint();              // POST  /{id}/restore  (literal verb path)

        group.MapFinalizeUploadEndpoint();           // POST  /{id}/finalize
        group.MapGetFileDownloadUrlEndpoint();       // GET   /{id}/url
        group.MapChangeFileVisibilityEndpoint();     // PATCH /{id}/visibility
        group.MapGetFileMetadataEndpoint();          // GET   /{id}
        group.MapDeleteFileEndpoint();               // DELETE /{id}

        // Recurring Hangfire jobs (orphan + retention purges). Registration here matches the
        // pattern Billing uses for MonthlyInvoiceJob.
        var jobManager = endpoints.ServiceProvider.GetService<IRecurringJobManager>();
        if (jobManager is not null)
        {
            jobManager.AddOrUpdate<PurgeOrphanedFilesJob>(
                "files-purge-orphans",
                j => j.RunAsync(CancellationToken.None),
                "0 * * * *", // hourly
                new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });

            jobManager.AddOrUpdate<PurgeDeletedFilesJob>(
                "files-purge-deleted",
                j => j.RunAsync(CancellationToken.None),
                "30 3 * * *", // daily 03:30 UTC
                new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
        }

        // One-shot upgrade step (#1410): public files uploaded before visibility lived in the key are
        // moved under public/, which is all bucket policies let anonymous readers see. Enqueued on every
        // start: it is idempotent, reads a partial index that is empty once nothing is left to move, and
        // per-file row locks make overlapping runs (several instances, retries) safe.
        using (var scope = endpoints.ServiceProvider.CreateScope())
        {
            scope.ServiceProvider.GetService<IJobService>()?
                .Enqueue<MigrateLegacyPublicFileKeysJob>(j => j.RunAsync(CancellationToken.None));
        }
    }
}
