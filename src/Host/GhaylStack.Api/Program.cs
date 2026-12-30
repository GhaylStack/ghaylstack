using System.Text.Json;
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

var builder = WebApplication.CreateBuilder(args);
DevelopmentSettings.AddLocalOverride(builder);
if (builder.Environment.IsProduction())
{
    CheckProductionSettings(builder.Configuration);
}

var services = builder.Services;
services.ConfigureHttpJsonOptions(static json => json.SerializerOptions.Converters.Add(new EnumNames()));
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

namespace GhaylStack.Api
{
    // An explicit converter on a contract enum takes precedence over the API default.
    file sealed class EnumNames : JsonConverterFactory
    {
        private readonly JsonStringEnumConverter _names = new();

        public override bool CanConvert(Type typeToConvert) =>
            typeToConvert.IsEnum && !typeToConvert.IsDefined(typeof(JsonConverterAttribute), inherit: false);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            _names.CreateConverter(typeToConvert, options);
    }
}
