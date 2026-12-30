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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

[assembly: GhaylModule(typeof(GhaylStack.Modules.Files.FilesModule), 350)]

namespace GhaylStack.Modules.Files;

public sealed class FilesModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        PermissionConstants.Register(FilesPermissions.All);

        var services = builder.Services;
        var settings = builder.Configuration.GetSection("Files");
        services.Configure<FilesOptions>(settings);
        services.Configure<UploadCleanupOptions>(settings.GetSection("UploadCleanup"));
        services.TryAddScoped<IUploadCleanupEvidence, CompletedUploadEvidence>();
        services.AddFileScanning(builder.Configuration, builder.Environment);

        services.AddGhaylDbContext<FilesDbContext>();
        services.AddScoped<IDbInitializer, FilesDbInitializer>();
        services.AddHealthChecks().AddDbContextCheck<FilesDbContext>("db:files", HealthStatus.Unhealthy);

        services.AddScoped<IFileAccessPolicy>(_ => new DefaultUploaderOnlyPolicy("MyFiles"));
        services.AddScoped<IFileAccessPolicy>(_ => new DefaultUploaderOnlyPolicy("User"));
        services.AddScoped<FileAccessPolicyRegistry>();
        services.AddScoped<FileStorageRelocator>();
        services.AddTransient<MigrateLegacyPublicFileKeysJob>();
        services.AddValidatorsFromAssemblyContaining<FilesModule>();
        services.AddIntegrationEventHandlers(typeof(FilesModule).Assembly);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var version = new ApiVersion(1);
        var versions = endpoints.NewApiVersionSet().HasApiVersion(version).ReportApiVersions().Build();
        var files = endpoints.MapGroup("api/v{version:apiVersion}/files")
            .WithApiVersionSet(versions)
            .MapToApiVersion(version)
            .WithTags("Files")
            .RequireAuthorization();

        files.MapRequestUploadUrlEndpoint();
        files.MapFinalizeUploadEndpoint();
        files.MapGetFileMetadataEndpoint();
        files.MapGetFileDownloadUrlEndpoint();
        files.MapChangeFileVisibilityEndpoint();
        files.MapListMyFilesEndpoint();
        files.MapListSharedFilesEndpoint();
        files.MapListTrashedFilesEndpoint();
        files.MapDeleteFileEndpoint();
        files.MapRestoreFileEndpoint();

        RegisterMaintenance(endpoints.ServiceProvider);
    }

    private static void RegisterMaintenance(IServiceProvider root)
    {
        using var scope = root.CreateScope();
        var services = scope.ServiceProvider;
        var recurring = services.GetService<IRecurringJobManager>();
        if (recurring is not null)
        {
            recurring.AddOrUpdate<PurgeOrphanedFilesJob>(
                "files-purge-orphans",
                job => job.RunAsync(CancellationToken.None),
                Cron.Hourly(),
                new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
            recurring.AddOrUpdate<PurgeDeletedFilesJob>(
                "files-purge-deleted",
                job => job.RunAsync(CancellationToken.None),
                Cron.Daily(3, 30),
                new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
        }

        services.GetService<IJobService>()?
            .Enqueue<MigrateLegacyPublicFileKeysJob>(job => job.RunAsync(CancellationToken.None));
    }
}
