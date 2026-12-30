using System.Text.Json.Serialization;
using GhaylStack.Api;
using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Storage.Local;
using GhaylStack.Framework.Web;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Files.Services.Delivery;
using GhaylStack.Modules.Identity.Domain;
using GhaylStack.Modules.Identity.Services;
using GhaylStack.Modules.Multitenancy;
using GhaylStack.Modules.Multitenancy.Domain;
using Modules = GhaylStack.Modules;

if (System.Reflection.Assembly.GetEntryAssembly() == typeof(Program).Assembly)
{
    await Console.Error.WriteLineAsync("This experiment runs only through the isolated integration test fixture.").ConfigureAwait(false);
    Environment.ExitCode = 1;
    return;
}

var builder = WebApplication.CreateBuilder(args);
DevelopmentSettings.AddLocalOverride(builder);
if (builder.Environment.IsProduction())
{
    CheckProductionSettings(builder.Configuration);
}

var services = builder.Services;
// API v1 exposes known flag combinations by name and unrecognized masks as numbers.
services.ConfigureHttpJsonOptions(static json =>
    json.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
services.AddMediator(options =>
{
    options.ServiceLifetime = ServiceLifetime.Scoped;
    options.Assemblies =
    [
        typeof(Modules.Identity.IdentityModule),
        typeof(Modules.Identity.Contracts.Authorization.IdentityPermissions),
        typeof(Modules.Multitenancy.MultitenancyModule),
        typeof(Modules.Multitenancy.Contracts.Authorization.MultitenancyPermissions),
        typeof(Modules.Auditing.AuditingModule),
        typeof(Modules.Auditing.Contracts.Authorization.AuditingPermissions),
        typeof(Modules.Files.FilesModule),
        typeof(Modules.Files.Contracts.Authorization.FilesPermissions),
        typeof(Modules.Webhooks.WebhooksModule),
        typeof(Modules.Webhooks.Contracts.Authorization.WebhooksPermissions),
        typeof(Modules.Billing.BillingModule),
        typeof(Modules.Billing.Contracts.Authorization.BillingPermissions),
        typeof(Modules.Catalog.CatalogModule),
        typeof(Modules.Catalog.Contracts.Authorization.CatalogPermissions),
        typeof(Modules.Organizations.OrganizationsModule),
        typeof(Modules.Organizations.Contracts.Authorization.OrganizationsPermissions),
        typeof(Modules.Workflows.WorkflowsModule),
        typeof(Modules.Workflows.Contracts.WorkflowPermissions),
        typeof(Modules.Reporting.ReportingModule),
        typeof(Modules.Reporting.Contracts.ReportPermissions),
        typeof(Modules.Tickets.TicketsModule),
        typeof(Modules.Tickets.Contracts.Authorization.TicketsPermissions),
        typeof(Modules.Chat.ChatModule),
        typeof(Modules.Chat.Contracts.Authorization.ChatPermissions),
        typeof(Modules.Notifications.NotificationsModule),
        typeof(Modules.Notifications.Contracts.Authorization.NotificationPermissions)
    ];
});

builder.AddGhaylPlatform(static features =>
{
    features.EnableCaching = true;
    features.EnableMailing = true;
    features.EnableJobs = true;
    features.EnableQuotas = true;
    features.EnableSse = true;
    features.EnableRealtime = true;
});
services.AddEventingCore(builder.Configuration);
builder.AddModules(
    typeof(Modules.Identity.IdentityModule).Assembly,
    typeof(Modules.Multitenancy.MultitenancyModule).Assembly,
    typeof(Modules.Auditing.AuditingModule).Assembly,
    typeof(Modules.Files.FilesModule).Assembly,
    typeof(Modules.Webhooks.WebhooksModule).Assembly,
    typeof(Modules.Billing.BillingModule).Assembly,
    typeof(Modules.Catalog.CatalogModule).Assembly,
    typeof(Modules.Organizations.OrganizationsModule).Assembly,
    typeof(Modules.Workflows.WorkflowsModule).Assembly,
    typeof(Modules.Reporting.ReportingModule).Assembly,
    typeof(Modules.Tickets.TicketsModule).Assembly,
    typeof(Modules.Chat.ChatModule).Assembly,
    typeof(Modules.Notifications.NotificationsModule).Assembly);

var billing = builder.Configuration.GetSection(TenantBillingOptions.SectionName)
    .Get<TenantBillingOptions>() ?? new TenantBillingOptions();
var access = new TenantAccessWindow(billing.GracePeriodDays);
services.AddSingleton(access);
services.AddFileGrantIdentity(access.Allows);
services.AddManagedFileDelivery(builder.Configuration);
services.AddPublicBrandImage<GhaylUser>();
services.AddPublicBrandImage<TenantTheme>();
services.AddHostedService<OrphanedOutboxRecurringJobCleanupService>();

var app = builder.Build();
var ownsDatabase = app.Services.GetKeyedService<Func<string?, bool>>("FreshInstallationDatabase");
if (!app.Environment.IsDevelopment() || ownsDatabase is null ||
    !ownsDatabase(app.Configuration["DatabaseOptions:ConnectionString"]))
{
    throw new InvalidOperationException("The fresh-installation fixture must own the test database.");
}

app.UseGhaylMultiTenantDatabases();
app.UseGhaylPlatform(static pipeline =>
{
    pipeline.MapModules = true;
    pipeline.UseQuotas = true;
    pipeline.MapSseEndpoints = true;
    pipeline.MapRealtime = true;
    pipeline.ServeStaticFiles = true;
    pipeline.BeforeStaticFiles = static files =>
    {
        files.UseLocalUploadProtection();
        files.UseManagedFileDelivery();
        files.UseLocalDownloadProtection();
    };
});

app.MapGet("/", static () => Results.Ok(new { message = "hello world!" }))
    .WithTags("GhaylStack")
    .AllowAnonymous();

await app.RunAsync().ConfigureAwait(false);

static void CheckProductionSettings(IConfiguration configuration)
{
    string[] required = ["DatabaseOptions:ConnectionString", "CachingOptions:Redis", "JwtOptions:SigningKey"];
    var missing = Array.Find(required, key => string.IsNullOrWhiteSpace(configuration[key]));
    if (missing is not null)
    {
        throw new InvalidOperationException($"The production setting '{missing}' is required.");
    }

    const string originKey = "FrontendOptions:DefaultOrigin";
    if (!Uri.TryCreate(configuration[originKey], UriKind.Absolute, out var origin)
        || (origin.Scheme != Uri.UriSchemeHttps && origin.Scheme != Uri.UriSchemeHttp))
    {
        throw new InvalidOperationException($"The production setting '{originKey}' must be an absolute HTTP or HTTPS origin.");
    }
}
