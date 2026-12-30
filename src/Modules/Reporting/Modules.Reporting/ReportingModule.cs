using Asp.Versioning;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Reporting.Contracts;
using GhaylStack.Modules.Reporting.Contracts.v1;
using GhaylStack.Modules.Reporting.Rendering;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

[assembly: GhaylModule(typeof(GhaylStack.Modules.Reporting.ReportingModule), order: 950)]

namespace GhaylStack.Modules.Reporting;

public sealed class ReportingModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        PermissionConstants.Register(ReportPermissions.All);

        var services = builder.Services;
        services.AddOptions<ReportingOptions>()
            .Bind(builder.Configuration.GetSection("Reporting"))
            .Validate(static o => o.MaxExportRows is >= 1 and <= 20_000,
                "Reporting:MaxExportRows must be between 1 and 20000.")
            .Validate(static o => o.MaxPreviewSize is >= 1 and <= 200,
                "Reporting:MaxPreviewSize must be between 1 and 200.")
            .Validate(static o => o.MaxScopeMemberships is >= 1 and <= 100_000,
                "Reporting:MaxScopeMemberships must be between 1 and 100000.")
            .Validate(static o => o.MaxFileBytes is >= 1024 and <= 67_108_864,
                "Reporting:MaxFileBytes must be between 1024 and 67108864.")
            .Validate(static o => o.MemoryMiB is >= 64 and <= 2048,
                "Reporting:MemoryMiB must be between 64 and 2048.")
            .Validate(static o => o.MaxConcurrent is >= 1 and <= 8,
                "Reporting:MaxConcurrent must be between 1 and 8.")
            .Validate(static o => o.TimeoutSeconds is >= 1 and <= 300,
                "Reporting:TimeoutSeconds must be between 1 and 300.")
            .Validate(static o => o.ValidWorker(),
                "Omit both PDF worker settings or provide an HTTPS URL without credentials, query or fragment and a token of at least 32 ASCII letters or digits.")
            .ValidateOnStart();

        services.AddSingleton<ReportCapacity>();
        services.AddSingleton<SharedChromium>();
        services.AddSingleton<PdfReportRenderer>();
        services.AddSingleton<IHtmlPdfPrinter>(static sp => sp.GetRequiredService<PdfReportRenderer>());

        services.AddScoped<ReportService>();
        services.AddScoped<IReportRenderer, CsvReportRenderer>();
        services.AddScoped<IReportRenderer, ExcelReportRenderer>();
        services.AddScoped<IReportRenderer>(static sp => sp.GetRequiredService<PdfReportRenderer>());
        services.AddScoped<IReportRenderer, PrintReportRenderer>();
    }

    public void ConfigureMiddleware(IApplicationBuilder app)
    {
        // Report access and export auditing run in the request handlers.
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var versions = endpoints.NewApiVersionSet()
            .HasApiVersion(new ApiVersion(majorVersion: 1))
            .ReportApiVersions()
            .Build();

        var reports = endpoints.MapGroup("api/v{version:apiVersion}/reports")
            .WithApiVersionSet(versions)
            .WithTags("Reporting")
            .RequireAuthorization()
            .RequirePermission(ReportPermissions.View)
            .WithMetadata(new NoAuditAttribute { BodyOnly = true });

        reports.MapGet("", static async (IMediator mediator, CancellationToken cancellationToken) =>
        {
            var definitions = await mediator.Send(new ListReportsQuery(), cancellationToken).ConfigureAwait(false);
            return Results.Ok(definitions);
        }).WithName("ListReports");

        reports.MapGet("/{id}/units", static async (string id, IMediator mediator, CancellationToken cancellationToken) =>
        {
            var units = await mediator.Send(new ListReportUnitsQuery(id), cancellationToken).ConfigureAwait(false);
            return Results.Ok(units);
        }).WithName("ListReportUnits");

        reports.MapPost("/{id}/preview", static async (
            string id, ReportParameters parameters, IMediator mediator, CancellationToken cancellationToken) =>
        {
            var query = new PreviewReportQuery(id, parameters);
            var preview = await mediator.Send(query, cancellationToken).ConfigureAwait(false);
            return Results.Ok(preview);
        }).WithName("PreviewReport");

        reports.MapPost("/{id}/export/{format}", static async (
            string id, string format, ReportParameters parameters, IMediator mediator,
            HttpResponse response, CancellationToken cancellationToken) =>
        {
            var query = new ExportReportQuery(id, format, parameters);
            var file = await mediator.Send(query, cancellationToken).ConfigureAwait(false);

            response.Headers.CacheControl = "private, no-store";
            response.Headers.XContentTypeOptions = "nosniff";
            var extension = format == "print" ? "html" : format;
            return Results.File(file.Bytes, file.MediaType, $"{id}.{extension}");
        }).WithName("ExportReport");
    }
}
