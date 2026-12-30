using Asp.Versioning;
using GhaylStack.Framework.Eventing;
using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Constants;
using GhaylStack.Framework.Web.Modules;
using GhaylStack.Modules.Billing.Contracts.Authorization;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Features.v1.Invoices.GenerateInvoices;
using GhaylStack.Modules.Billing.Features.v1.Invoices.GetInvoiceById;
using GhaylStack.Modules.Billing.Features.v1.Invoices.GetInvoicePdf;
using GhaylStack.Modules.Billing.Features.v1.Invoices.GetInvoices;
using GhaylStack.Modules.Billing.Features.v1.Invoices.GetMyInvoices;
using GhaylStack.Modules.Billing.Features.v1.Invoices.IssueInvoice;
using GhaylStack.Modules.Billing.Features.v1.Invoices.MarkInvoicePaid;
using GhaylStack.Modules.Billing.Features.v1.Invoices.VoidInvoice;
using GhaylStack.Modules.Billing.Features.v1.Plans.CreatePlan;
using GhaylStack.Modules.Billing.Features.v1.Plans.GetPlans;
using GhaylStack.Modules.Billing.Features.v1.Plans.UpdatePlan;
using GhaylStack.Modules.Billing.Features.v1.Subscriptions.AssignSubscription;
using GhaylStack.Modules.Billing.Features.v1.Subscriptions.GetSubscription;
using GhaylStack.Modules.Billing.Features.v1.Usage.CaptureUsageSnapshots;
using GhaylStack.Modules.Billing.Features.v1.Usage.GetUsageSnapshots;
using GhaylStack.Modules.Billing.Features.v1.Wallets.ApproveTopupRequest;
using GhaylStack.Modules.Billing.Features.v1.Wallets.CreateTopupRequest;
using GhaylStack.Modules.Billing.Features.v1.Wallets.GetMyTopupRequests;
using GhaylStack.Modules.Billing.Features.v1.Wallets.GetMyWallet;
using GhaylStack.Modules.Billing.Features.v1.Wallets.GetTopupRequests;
using GhaylStack.Modules.Billing.Features.v1.Wallets.RejectTopupRequest;
using GhaylStack.Modules.Billing.Reporting;
using GhaylStack.Modules.Billing.Services;
using GhaylStack.Modules.Reporting.Contracts;
using Hangfire;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

[assembly: GhaylModule(typeof(GhaylStack.Modules.Billing.BillingModule), 500)]

namespace GhaylStack.Modules.Billing;

public sealed class BillingModule : IModule
{
    public void ConfigureServices(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        PermissionConstants.Register(BillingPermissions.All);

        var services = builder.Services;
        services.AddOptions<BillingCurrencyOptions>()
            .Bind(builder.Configuration.GetSection(BillingCurrencyOptions.SectionName))
            .Validate(static options => BillingCurrencyOptions.IsCurrencyCode(options.DefaultCurrency),
                "Billing:DefaultCurrency must contain three uppercase letters.")
            .ValidateOnStart();

        services.AddGhaylDbContext<BillingDbContext>();
        services.AddScoped<IDbInitializer, BillingDbInitializer>();
        services.AddHealthChecks().AddDbContextCheck<BillingDbContext>("db:billing", HealthStatus.Unhealthy);

        services.AddScoped<IUsageReporter, UsageReporter>();
        services.AddScoped<IBillingService, BillingService>();
        services.AddScoped<IReportDataProvider, BillingReportProvider>();
        services.AddSingleton<IInvoicePdfRenderer, InvoicePdfRenderer>();
        services.AddIntegrationEventHandlers(typeof(BillingModule).Assembly);
    }

    public void ConfigureMiddleware(IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        using var scope = app.ApplicationServices.CreateScope();
        scope.ServiceProvider.GetService<IRecurringJobManager>()?.AddOrUpdate<MonthlyInvoiceJob>(
            "billing-monthly-invoices",
            job => job.RunAsync(CancellationToken.None),
            Cron.Monthly(1, 0, 5),
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var version = new ApiVersion(1);
        var versions = endpoints.NewApiVersionSet().HasApiVersion(version).ReportApiVersions().Build();
        var billing = endpoints.MapGroup("api/v{version:apiVersion}/billing")
            .WithApiVersionSet(versions)
            .MapToApiVersion(version)
            .WithTags("Billing")
            .RequireAuthorization();

        billing.MapGetPlansEndpoint();
        billing.MapCreatePlanEndpoint();
        billing.MapUpdatePlanEndpoint();
        billing.MapGetMySubscriptionEndpoint();
        billing.MapGetSubscriptionEndpoint();
        billing.MapAssignSubscriptionEndpoint();

        billing.MapGetUsageSnapshotsEndpoint();
        billing.MapCaptureUsageSnapshotsEndpoint();
        billing.MapGetMyInvoicesEndpoint();
        billing.MapGetInvoicesEndpoint();
        billing.MapGetInvoiceByIdEndpoint();
        billing.MapGetInvoicePdfEndpoint();
        billing.MapGenerateInvoicesEndpoint();
        billing.MapIssueInvoiceEndpoint();
        billing.MapMarkInvoicePaidEndpoint();
        billing.MapVoidInvoiceEndpoint();

        billing.MapGetMyWalletEndpoint();
        billing.MapGetMyTopupRequestsEndpoint();
        billing.MapCreateTopupRequestEndpoint();
        billing.MapGetTopupRequestsEndpoint();
        billing.MapApproveTopupRequestEndpoint();
        billing.MapRejectTopupRequestEndpoint();
    }
}
