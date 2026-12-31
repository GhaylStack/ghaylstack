using System.Data.Common;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Jobs.Services;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using GhaylStack.Modules.Multitenancy.Contracts;
using GhaylStack.Modules.Multitenancy.Contracts.Dtos;
using GhaylStack.Modules.Multitenancy.Contracts.Events;
using GhaylStack.Modules.Multitenancy.Contracts.v1.CreateTenant;
using GhaylStack.Modules.Multitenancy.Contracts.v1.UpdateTenantTheme;
using GhaylStack.Modules.Multitenancy.Data;
using GhaylStack.Modules.Multitenancy.Features.v1.CreateTenant;
using GhaylStack.Modules.Multitenancy.Features.v1.UpdateTenantTheme;
using GhaylStack.Modules.Multitenancy.Localization;
using GhaylStack.Modules.Multitenancy.Provisioning;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Multitenancy.Tests.Support;
using NSubstitute;
using NSubstitute.Extensions;

namespace GhaylStack.Modules.Multitenancy.Tests.Acceptance;

public sealed class TenantLifecycleContractTests
{
    private const string Owner = "North";
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly DateTime Start = new(2032, 1, 31, 23, 17, 42, DateTimeKind.Utc);
    private static readonly DateTime End = new(2032, 2, 29, 23, 17, 42, DateTimeKind.Utc);

    [Fact]
    public void Billing_section_binds_each_setting_independently()
    {
        Assert.Equal("Billing", TenantBillingOptions.SectionName);
        var defaults = new TenantBillingOptions();
        Assert.Equal(("free", 7, 7),
            (defaults.DefaultPlanKey, defaults.GracePeriodDays, defaults.ExpiryNotificationLeadDays));
        using var services = Services();
        var settings = services.GetRequiredService<IOptions<TenantBillingOptions>>().Value;
        Assert.Equal(("trial", 0, 11),
            (settings.DefaultPlanKey, settings.GracePeriodDays, settings.ExpiryNotificationLeadDays));
    }

    [Theory]
    [InlineData(null, "trial")]
    [InlineData(" \t", "trial")]
    [InlineData(" Team ", " Team ")]
    public async Task Creation_uses_the_catalog_owner_and_the_resolved_calendar_term(string? key, string expected)
    {
        var flow = new Creation();
        var command = flow.Command with { PlanKey = key };
        var provisioning = Substitute.For<ITenantProvisioningService>();
        var run = new TenantProvisioning(Owner, "run-42");
        run.MarkRunning("Database");
        provisioning.StartAsync(Owner, Token).Returns(_ =>
        {
            flow.Buffer.Received(1).Store(Owner, command.AdminPassword);
            return Task.FromResult(run);
        });

        var response = await flow.Handler(provisioning).Handle(command, Token);

        var query = Assert.Single(flow.Billing.ReceivedCalls()).GetArguments();
        Assert.Equal(expected, Assert.IsType<GetPlanTermQuery>(query[0]).PlanKey);
        Assert.Equal(Token, Assert.IsType<CancellationToken>(query[1]));
        Assert.Single(flow.Catalog.ReceivedCalls());
        Assert.Single(provisioning.ReceivedCalls());
        var append = Assert.Single(flow.Outbox.ReceivedCalls()).GetArguments();
        var subscription = Assert.IsType<TenantSubscribedIntegrationEvent>(append[0]);
        Assert.NotEqual(Guid.Empty, subscription.Id);
        Assert.Equal(new TenantSubscribedIntegrationEvent(subscription.Id, Start, Owner, "run-42",
            "Multitenancy", flow.PlanId, "Team", Start, End), subscription);
        Assert.Equal(DateTimeKind.Utc, subscription.PeriodEndUtc.Kind);
        Assert.Equal(Token, Assert.IsType<CancellationToken>(append[1]));
        Assert.Equal(new CreateTenantCommandResponse(Owner, "run-42", "Running"), response);
    }

    [Theory]
    [InlineData(false, "Team", 1)]
    [InlineData(true, " ", 1)]
    [InlineData(true, "Team", 0)]
    [InlineData(true, "Team", -1)]
    public async Task Invalid_term_prevents_all_writes(bool hasPlanId, string key, int months)
    {
        var flow = new Creation();
        var provisioning = Substitute.For<ITenantProvisioningService>();
        var term = new PlanTermResponse(hasPlanId ? flow.PlanId : Guid.Empty, key, "Team", default, months, 0m, "USD");
        var handler = flow.Handler(provisioning, term: term);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.Handle(flow.Command, Token).AsTask());
        Assert.Equal("Multitenancy.InvalidBillingTerm", failure.Message);
        Assert.Empty(flow.Catalog.ReceivedCalls());
        Assert.Empty(flow.Buffer.ReceivedCalls());
        Assert.Empty(provisioning.ReceivedCalls());
        Assert.Empty(flow.Outbox.ReceivedCalls());
    }

    [Fact]
    public async Task Null_command_precedes_cancellation_and_neither_reaches_billing()
    {
        var flow = new Creation();
        var handler = flow.Handler(Substitute.For<ITenantProvisioningService>());
        using var request = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await request.CancelAsync();
        await Assert.ThrowsAsync<ArgumentNullException>("command",
            async () => await handler.Handle(null!, request.Token).ConfigureAwait(true));
        var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            handler.Handle(flow.Command, request.Token).AsTask());
        Assert.Equal(request.Token, canceled.CancellationToken);
        Assert.Empty(flow.Billing.ReceivedCalls());
        Assert.Empty(flow.Catalog.ReceivedCalls());
    }

    [Theory]
    [InlineData("north", "run")]
    [InlineData(Owner, " \t")]
    public async Task Unusable_run_retains_adapter_handoff_and_prevents_subscription(string owner, string correlation)
    {
        var flow = new Creation();
        var provisioning = Substitute.For<ITenantProvisioningService>();
        provisioning.StartAsync(Owner, Token).Returns(new TenantProvisioning(owner, correlation));
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            flow.Handler(provisioning).Handle(flow.Command, Token).AsTask());
        Assert.Equal("Multitenancy.InvalidProvisioningRun", failure.Message);
        flow.Buffer.Received(1).Store(Owner, flow.Command.AdminPassword);
        Assert.Single(flow.Buffer.ReceivedCalls());
        Assert.Empty(flow.Outbox.ReceivedCalls());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Commit_fault_preserves_the_generation_that_owns_the_durable_attempt(bool afterCommit)
    {
        var fault = new ReservationFault(afterCommit);
        await using var db = Database(fault);
        await OpenAsync(db);
        using var services = Services();
        var buffer = services.GetRequiredService<ITenantInitialPasswordBuffer>();
        var earlier = Guid.NewGuid().ToString("N");
        buffer.Store(Owner, earlier);
        var flow = new Creation();
        var provisioning = Provisioning(db);
        var handler = flow.Handler(provisioning, buffer);
        fault.Armed = true;

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            handler.Handle(flow.Command, Token).AsTask());

        Assert.Same(fault.Failure, failure);
        Assert.Null(db.Database.CurrentTransaction);
        Assert.Empty(db.ChangeTracker.Entries());
        Assert.Empty(flow.Outbox.ReceivedCalls());
        Assert.Equal(afterCommit ? flow.Command.AdminPassword : earlier, buffer.TryConsume("north"));
        Assert.Null(buffer.TryConsume(Owner));
        var stored = await provisioning.GetLatestAsync(Owner, Token);
        if (!afterCommit)
        {
            Assert.Null(stored);
            Assert.False(await db.TenantProvisioningSteps.AnyAsync(Token));
            return;
        }

        Assert.NotNull(stored);
        Assert.True(Guid.TryParseExact(stored.CorrelationId, "D", out _));
        Assert.Equal(TenantProvisioningStatus.Pending, stored.Status);
        Assert.Equal(Enum.GetValues<TenantProvisioningStepName>(), stored.Steps.Select(step => step.Step));
        Assert.All(stored.Steps, step => Assert.Equal(TenantProvisioningStatus.Pending, step.Status));
        var conflict = await Assert.ThrowsAsync<CustomException>(() => provisioning.RetryAsync(Owner, Token));
        Assert.Equal("Multitenancy.ProvisioningAlreadyRunning", conflict.MessageKey);
        Assert.Equal(Owner, Assert.Single(conflict.MessageArgs));
        Assert.Equal(stored.Id, (await provisioning.GetLatestAsync(Owner, Token))?.Id);
    }

    [Fact]
    public async Task Exact_tenant_lookup_precedes_rejection_of_an_existing_transaction()
    {
        await using var db = Database();
        await OpenAsync(db);
        var service = Provisioning(db);
        await using var transaction = await db.Database.BeginTransactionAsync(Token);
        var missing = await Assert.ThrowsAsync<NotFoundException>(() => service.StartAsync("north", Token));
        Assert.Equal("Multitenancy.TenantNotFoundForProvisioning", missing.MessageKey);
        Assert.Equal(typeof(MultitenancyResources), missing.ResourceSource);
        Assert.Equal("north", Assert.Single(missing.MessageArgs));
        var blocked = await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartAsync(Owner, Token));
        Assert.Equal("Provisioning must start outside an existing catalog transaction.", blocked.Message);
        Assert.Same(transaction, db.Database.CurrentTransaction);
        Assert.False(await db.TenantProvisionings.AnyAsync(Token));
    }

    [Fact]
    public async Task Checkpoints_require_both_identities_and_only_completion_permits_activation()
    {
        const TenantProvisioningStepName seeding = TenantProvisioningStepName.Seeding;
        await using var db = Database();
        await OpenAsync(db);
        var service = Provisioning(db);
        await service.EnsureCanActivateAsync(Owner, Token);
        var missing = await Assert.ThrowsAsync<NotFoundException>(() => service.GetStatusAsync(Owner, Token));
        Assert.Equal("Multitenancy.ProvisioningNotFound", missing.MessageKey);
        foreach (var tenant in new[] { Owner, "South" })
        {
            var run = new TenantProvisioning(tenant, "shared");
            run.Steps.Add(new TenantProvisioningStep(run.Id, seeding));
            db.TenantProvisionings.Add(run);
        }

        await db.SaveChangesAsync(Token);
        db.ChangeTracker.Clear();
        var wrong = await Assert.ThrowsAsync<NotFoundException>(() =>
            service.MarkCompletedAsync("north", "shared", Token));
        Assert.Equal("Multitenancy.ProvisioningCorrelationNotFound", wrong.MessageKey);
        Assert.Collection(wrong.MessageArgs, arg => Assert.Equal("shared", arg), arg => Assert.Equal("north", arg));
        var absent = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.MarkRunningAsync(Owner, "shared", TenantProvisioningStepName.CacheWarm, Token));
        Assert.Equal("The provisioning attempt does not contain the requested step.", absent.Message);
        Assert.True(await service.MarkRunningAsync(Owner, "shared", seeding, Token));
        var denied = await Assert.ThrowsAsync<CustomException>(() => service.EnsureCanActivateAsync(Owner, Token));
        Assert.Equal("Multitenancy.TenantNotProvisioned", denied.MessageKey);
        Assert.Collection(denied.MessageArgs, arg => Assert.Equal(Owner, arg), arg => Assert.Equal("Running", arg));
        await service.MarkStepCompletedAsync(Owner, "shared", seeding, Token);
        var before = await service.GetStatusAsync(Owner, Token);
        Assert.Equal("Running", before.Status);
        Assert.Equal("Completed", Assert.Single(before.Steps).Status);
        Assert.False(await service.MarkRunningAsync(Owner, "shared", seeding, Token));
        await service.MarkStepCompletedAsync(Owner, "shared", seeding, Token);
        await service.MarkCompletedAsync(Owner, "shared", Token);
        await service.EnsureCanActivateAsync(Owner, Token);

        var after = await service.GetStatusAsync(Owner, Token);
        Assert.Equal("Completed", after.Status);
        Assert.Null(after.CurrentStep);
        Assert.Equal(Assert.Single(before.Steps), Assert.Single(after.Steps));
        Assert.Equal("Pending", (await service.GetStatusAsync("South", Token)).Status);
    }

    [Theory]
    [InlineData("AUTHORIZATION unavailable", "[redacted]")]
    [InlineData("Data Source = synthetic", "[redacted]")]
    [InlineData("Database unavailable", "Database unavailable")]
    [InlineData("phase=waiting", "phase=waiting")]
    public async Task Failure_detail_is_filtered_at_write_and_again_for_historical_rows(string detail, string display)
    {
        await using var db = Database();
        await OpenAsync(db);
        var service = Provisioning(db);
        var run = new TenantProvisioning(Owner, "history");
        var step = new TenantProvisioningStep(run.Id, TenantProvisioningStepName.Migrations);
        run.Steps.Add(step);
        run.Steps.Add(new TenantProvisioningStep(run.Id, TenantProvisioningStepName.Database));
        run.MarkFailed("Migrations", detail);
        step.MarkFailed(detail);
        db.TenantProvisionings.Add(run);
        await db.SaveChangesAsync(Token);
        db.ChangeTracker.Clear();

        var status = await service.GetStatusAsync(Owner, Token);
        Assert.Equal(display, status.Error);
        Assert.Equal(["Database", "Migrations"], status.Steps.Select(item => item.Step));
        var failed = status.Steps.Last();
        Assert.Equal(display, failed.Error);
        Assert.Equal(DateTimeKind.Utc, status.CreatedUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, status.CompletedUtc?.Kind);
        Assert.Equal(DateTimeKind.Utc, failed.CompletedUtc?.Kind);
        Assert.Null(failed.StartedUtc);
        Assert.Equal(detail, (await service.GetLatestAsync(Owner, Token))?.Error);
        Assert.Empty(db.ChangeTracker.Entries());

        await service.MarkFailedAsync(Owner, "history", TenantProvisioningStepName.Migrations, detail, Token);
        var persisted = await db.TenantProvisionings.AsNoTracking().Include(item => item.Steps).SingleAsync(Token);
        Assert.Equal(display, persisted.Error);
        Assert.Equal(display, persisted.Steps.Single(item => item.Step == TenantProvisioningStepName.Migrations).Error);
    }

    [Fact]
    public void Theme_reports_siblings_in_order_and_stops_at_the_first_failure_per_property()
    {
        var resources = MultitenancyResourcesLocalizerFactory.Create();
        var validator = new UpdateTenantThemeCommandValidator(resources);
        var required = Assert.Single(validator.Validate(new UpdateTenantThemeCommand(null!)).Errors);
        Assert.Equal("Theme", required.PropertyName);
        Assert.Equal(resources["Validation.ThemeRequired"].Value, required.ErrorMessage);
        var theme = new TenantThemeDto
        {
            LightPalette = new PaletteDto { Primary = " ", Secondary = "#١٢٣٤٥٦" },
            DarkPalette = null!,
            Typography = new TypographyDto
            {
                FontFamily = new string('a', 201), HeadingFontFamily = "inter, sans-serif",
                FontSizeBase = 9.99, LineHeightBase = 2.51
            },
            Layout = new LayoutDto { BorderRadius = "0.5rem", DefaultElevation = 25 },
            BrandAssets = new BrandAssetsDto { LogoDarkUrl = " ", FaviconUrl = "icon.png" }
        };
        var errors = validator.Validate(new UpdateTenantThemeCommand(theme)).Errors;
        Assert.Equal([
            "Theme.LightPalette.Primary", "Theme.LightPalette.Secondary", "Theme.DarkPalette",
            "Theme.Typography.FontFamily", "Theme.Typography.HeadingFontFamily",
            "Theme.Typography.FontSizeBase", "Theme.Typography.LineHeightBase",
            "Theme.Layout.BorderRadius", "Theme.Layout.DefaultElevation",
            "Theme.BrandAssets.LogoDarkUrl", "Theme.BrandAssets.FaviconUrl"
        ], errors.Select(error => error.PropertyName));
        Assert.Equal("NotEmptyValidator", errors[0].ErrorCode);
        Assert.Equal(resources["Validation.ColorMustBeHex", "Secondary"].Value, errors[1].ErrorMessage);
        Assert.Equal("NotNullValidator", errors[2].ErrorCode);
        Assert.Equal("MaximumLengthValidator", errors[3].ErrorCode);
        Assert.Equal(resources["Validation.FontFamilyWebSafe", "HeadingFontFamily"].Value, errors[4].ErrorMessage);
        Assert.Equal(resources["Validation.FontSizeBaseRange"].Value, errors[5].ErrorMessage);
        Assert.Equal(resources["Validation.LineHeightBaseRange"].Value, errors[6].ErrorMessage);
        Assert.Equal(resources["Validation.BorderRadiusInvalid"].Value, errors[7].ErrorMessage);
        Assert.Equal(resources["Validation.DefaultElevationRange"].Value, errors[8].ErrorMessage);
        Assert.Equal(resources["Validation.BrandAssetUrlInvalid", "LogoDarkUrl"].Value, errors[9].ErrorMessage);
        Assert.Equal(resources["Validation.BrandAssetUrlInvalid", "FaviconUrl"].Value, errors[10].ErrorMessage);
    }

    [Theory]
    [InlineData("١٢rem", 10d, 1d, 0)]
    [InlineData("1234567890123456789%", 24d, 2.5d, 24)]
    public void Theme_accepts_inclusive_limits_and_unicode_decimal_radius_digits(
        string radius, double size, double lineHeight, int elevation)
    {
        var validator = new UpdateTenantThemeCommandValidator(MultitenancyResourcesLocalizerFactory.Create());
        var theme = new TenantThemeDto
        {
            Typography = new TypographyDto { FontSizeBase = size, LineHeightBase = lineHeight },
            Layout = new LayoutDto { BorderRadius = radius, DefaultElevation = elevation },
            BrandAssets = new BrandAssetsDto { LogoDarkUrl = "DaTa:ImAgE/png;base64,AA==", FaviconUrl = "/icon.png" }
        };
        Assert.Empty(validator.Validate(new UpdateTenantThemeCommand(theme)).Errors);
    }

    private static TenantDbContext Database(params IInterceptor[] interceptors)
        => new(new DbContextOptionsBuilder<TenantDbContext>().UseSqlite("Data Source=:memory:")
            .AddInterceptors(interceptors).Options);

    private static async Task OpenAsync(TenantDbContext db)
    {
        await db.Database.OpenConnectionAsync(Token);
        await db.Database.EnsureCreatedAsync(Token);
    }

    private static TenantProvisioningService Provisioning(TenantDbContext db)
    {
        var store = Substitute.For<IMultiTenantStore<AppTenantInfo>>();
        store.GetAsync(Arg.Any<string>()).Returns(new AppTenantInfo(Owner, Owner));
        return new TenantProvisioningService(db, store, Substitute.For<IJobService>(),
            Substitute.For<IServiceScopeFactory>(), NullLogger<TenantProvisioningService>.Instance);
    }

    private sealed class ReservationFault(bool afterCommit) : DbTransactionInterceptor
    {
        internal bool Armed { get; set; }
        internal InvalidOperationException Failure { get; } = new("Interrupted catalog acknowledgement");

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Armed && !afterCommit)
            {
                throw Failure;
            }

            return ValueTask.FromResult(result);
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
            => Armed && afterCommit ? Task.FromException(Failure) : Task.CompletedTask;
    }

    private static ServiceProvider Services()
    {
        var host = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        host.Configuration["Billing:DefaultPlanKey"] = "trial";
        host.Configuration["Billing:GracePeriodDays"] = "0";
        host.Configuration["Billing:ExpiryNotificationLeadDays"] = "11";
        new MultitenancyModule().ConfigureServices(host);
        return host.Services.BuildServiceProvider();
    }

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Start);
    }

    private sealed class Creation
    {
        internal Guid PlanId { get; } = Guid.NewGuid();
        internal ITenantService Catalog { get; } = Substitute.For<ITenantService>();
        internal ITenantInitialPasswordBuffer Buffer { get; } = Substitute.For<ITenantInitialPasswordBuffer>();
        internal IMediator Billing { get; } = Substitute.For<IMediator>();
        internal IOutboxWriter Outbox { get; } = Substitute.For<IOutboxWriter>();
        internal CreateTenantCommand Command { get; } = new("requested", "North Team", null, "n@example.invalid",
            Guid.NewGuid().ToString("N"), "issuer");

        internal CreateTenantCommandHandler Handler(ITenantProvisioningService provisioning,
            ITenantInitialPasswordBuffer? buffer = null, PlanTermResponse? term = null)
        {
            var plan = term ?? new PlanTermResponse(PlanId, "Team", "Team", default, 1, 0m, "USD");
            Billing.ReturnsForAll<ValueTask<PlanTermResponse>>(_ => new(plan));
            Catalog.CreateAsync(Command.Id, Command.Name, null, Command.AdminEmail, Command.Issuer, "Team", End, Token)
                .Returns(Owner);
            return new CreateTenantCommandHandler(Catalog, provisioning, buffer ?? Buffer, Billing, Outbox,
                Options.Create(new TenantBillingOptions { DefaultPlanKey = "trial" }), new Clock());
        }
    }
}
