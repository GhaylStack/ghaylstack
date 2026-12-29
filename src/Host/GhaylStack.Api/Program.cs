using GhaylStack.Api;
using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Storage.Local;
using GhaylStack.Framework.Web;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Auditing;
using GhaylStack.Modules.Files.Services.Delivery;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Identity;
using GhaylStack.Modules.Identity.Services;
using GhaylStack.Modules.Identity.Contracts.v1.Tokens.TokenGeneration;
using GhaylStack.Modules.Identity.Features.v1.Tokens.TokenGeneration;
using GhaylStack.Modules.Multitenancy;
using GhaylStack.Modules.Multitenancy.Contracts.v1.GetTenantStatus;
using GhaylStack.Modules.Webhooks;
using GhaylStack.Modules.Billing;
using GhaylStack.Modules.Catalog;
using GhaylStack.Modules.Organizations;
using GhaylStack.Modules.Workflows;
using GhaylStack.Modules.Reporting;
using GhaylStack.Modules.Tickets;
using GhaylStack.Modules.Multitenancy.Features.v1.GetTenantStatus;
using System.Reflection;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
DevelopmentSettings.AddLocalOverride(builder);

// Serialize enums as string names (reads still accept names or integers). [Flags] enums (AuditTag, BodyCapture)
// opt back to numeric via their own NumericEnumConverter since comma-joined flag strings break bitwise consumers. Frontends mirror this as string unions.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

if (builder.Environment.IsProduction())
{
    static void Require(IConfiguration config, string key)
    {
        if (string.IsNullOrWhiteSpace(config[key]))
        {
            throw new InvalidOperationException($"Missing required configuration '{key}' in Production.");
        }
    }

    var config = builder.Configuration;
    Require(config, "DatabaseOptions:ConnectionString");
    Require(config, "CachingOptions:Redis");
    Require(config, "JwtOptions:SigningKey");

    // Password-reset / confirmation links are built from this; without it those flows can only 500.
    // Absolute http(s) only: on Unix, Uri.TryCreate also accepts "/path" as a file:// URI.
    if (!Uri.TryCreate(config["FrontendOptions:DefaultOrigin"], UriKind.Absolute, out Uri? defaultOrigin)
        || (defaultOrigin.Scheme != Uri.UriSchemeHttp && defaultOrigin.Scheme != Uri.UriSchemeHttps))
    {
        throw new InvalidOperationException(
            "Missing required configuration 'FrontendOptions:DefaultOrigin' in Production: set it to your dashboard URL, e.g. \"https://app.example.com\".");
    }
}

builder.Services.AddMediator(o =>
{
    o.ServiceLifetime = ServiceLifetime.Scoped;
    o.Assemblies = [
        typeof(GenerateTokenCommand),
        typeof(GenerateTokenCommandHandler),
        typeof(GetTenantStatusQuery),
        typeof(GetTenantStatusQueryHandler),
        typeof(GhaylStack.Modules.Auditing.Contracts.AuditEnvelope),
        typeof(GhaylStack.Modules.Auditing.Persistence.AuditDbContext),
        typeof(GhaylStack.Modules.Webhooks.Contracts.v1.CreateWebhookSubscription.CreateWebhookSubscriptionCommand),
        typeof(GhaylStack.Modules.Webhooks.WebhooksModule),
        typeof(GhaylStack.Modules.Billing.Contracts.BillingContractsMarker),
        typeof(GhaylStack.Modules.Billing.BillingModule),
        typeof(GhaylStack.Modules.Catalog.Contracts.CatalogContractsMarker),
        typeof(GhaylStack.Modules.Organizations.Contracts.OrganizationsContractsMarker),
        typeof(GhaylStack.Modules.Workflows.Contracts.WorkflowsContractsMarker),
        typeof(GhaylStack.Modules.Reporting.Contracts.ReportingContractsMarker),
        typeof(GhaylStack.Modules.Catalog.CatalogModule),
        typeof(GhaylStack.Modules.Organizations.OrganizationsModule),
        typeof(GhaylStack.Modules.Workflows.WorkflowsModule),
        typeof(GhaylStack.Modules.Reporting.ReportingModule),
        typeof(GhaylStack.Modules.Tickets.Contracts.TicketsContractsMarker),
        typeof(GhaylStack.Modules.Tickets.TicketsModule),
        typeof(GhaylStack.Modules.Files.Contracts.v1.Commands.RequestUploadUrlCommand),
        typeof(GhaylStack.Modules.Files.FilesModule),
        typeof(GhaylStack.Modules.Chat.Contracts.v1.Commands.CreateChannelCommand),
        typeof(GhaylStack.Modules.Chat.ChatModule),
        typeof(GhaylStack.Modules.Notifications.Contracts.v1.Commands.MarkNotificationReadCommand),
        typeof(GhaylStack.Modules.Notifications.NotificationsModule)];
});

var moduleAssemblies = new Assembly[]
{
    typeof(IdentityModule).Assembly,
    typeof(MultitenancyModule).Assembly,
    typeof(AuditingModule).Assembly,
    typeof(GhaylStack.Modules.Files.FilesModule).Assembly,
    typeof(WebhooksModule).Assembly,
    typeof(BillingModule).Assembly,
    typeof(CatalogModule).Assembly,
    typeof(OrganizationsModule).Assembly,
    typeof(WorkflowsModule).Assembly,
    typeof(ReportingModule).Assembly,
    typeof(TicketsModule).Assembly,
    typeof(GhaylStack.Modules.Chat.ChatModule).Assembly,
    typeof(GhaylStack.Modules.Notifications.NotificationsModule).Assembly,
};

builder.AddGhaylPlatform(o =>
{
    o.EnableCaching = true;
    o.EnableMailing = true;
    o.EnableJobs = true;
    o.EnableQuotas = true;
    o.EnableSse = true;
    o.EnableRealtime = true;
});

// The transactional outbox is framework infrastructure with exactly one owner
// (EventingDbContext), so the host registers it once for every module (issue #1349).
builder.Services.AddEventingCore(builder.Configuration);

builder.AddModules(moduleAssemblies);
var billing = builder.Configuration.GetSection(TenantBillingOptions.SectionName).Get<TenantBillingOptions>()
    ?? new TenantBillingOptions();
var fileAccessWindow = new TenantAccessWindow(billing.GracePeriodDays);
builder.Services.AddSingleton(fileAccessWindow);
builder.Services.AddFileGrantIdentity(fileAccessWindow.Allows);
builder.Services.AddManagedFileDelivery(builder.Configuration);
builder.Services.AddPublicBrandImage<GhaylStack.Modules.Identity.Domain.GhaylUser>();
builder.Services.AddPublicBrandImage<GhaylStack.Modules.Multitenancy.Domain.TenantTheme>();

// Self-heal deployments carrying retired per-module `{module}-outbox-dispatcher` Hangfire recurring jobs
// (the outbox is now dispatched by OutboxDispatcherHostedService). No-op once the storage is clean.
builder.Services.AddHostedService<GhaylStack.Api.OrphanedOutboxRecurringJobCleanupService>();

// Demo data is provisioned by the DbMigrator's `seed-demo` verb, not the API — the API never mutates data on startup.
// See src/Host/GhaylStack.DbMigrator/README.md.

var app = builder.Build();

app.UseGhaylMultiTenantDatabases();
app.UseGhaylPlatform(p =>
{
    p.MapModules = true;
    p.ServeStaticFiles = true;
    p.BeforeStaticFiles = static pipeline =>
    {
        // Admission precedes all object aliases, static responses and caching.
        pipeline.UseLocalUploadProtection();
        pipeline.UseManagedFileDelivery();
        pipeline.UseLocalDownloadProtection();
    };
    p.UseQuotas = true;
    p.MapSseEndpoints = true;
    p.MapRealtime = true;
});

app.MapGet("/", () => Results.Ok(new { message = "hello world!" }))
   .WithTags("GhaylStack")
   .AllowAnonymous();
await app.RunAsync();
