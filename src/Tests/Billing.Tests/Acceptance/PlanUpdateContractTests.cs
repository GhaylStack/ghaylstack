using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Asp.Versioning;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Billing;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Contracts.Authorization;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using GhaylStack.Modules.Billing.Features.v1.Plans.UpdatePlan;
using GhaylStack.Modules.Billing.Localization;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace GhaylStack.Billing.Tests.Acceptance;

public sealed class PlanUpdateContractTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Replaces_only_the_selected_row_and_preserves_identity_currency_and_status(
        bool inactive, bool noTracking)
    {
        var store = await Store.SeedAsync();
        var before = inactive ? store.Inactive : store.Active;
        var other = inactive ? store.Active : store.Inactive;
        var interval = inactive ? PlanInterval.Yearly : PlanInterval.Monthly;
        decimal? annual = inactive ? 47.1132m : null;
        var rates = new Dictionary<QuotaResource, decimal>
        {
            [QuotaResource.Users] = 0m,
            [QuotaResource.ActiveFeatureFlags] = 0.00123456m
        };
        var expectedRates = new Dictionary<QuotaResource, decimal>(rates);
        var command = new UpdatePlanCommand(before.Id, "  MiXeD terms  ", 5.6123m, rates, interval, annual);
        var saves = new SaveProbe();
        DateTime start, finish;
        await using (var db = store.Open(saves, noTracking))
        {
            var prior = noTracking ? null : await db.Plans.SingleAsync(p => p.Id == before.Id, Token);
            var oldRates = prior?.OverageRates;
            var handler = new UpdatePlanCommandHandler(dbContext: db);
            start = DateTime.UtcNow;
            ValueTask<Guid> pending = handler.Handle(command: command, cancellationToken: Token);
            Assert.Equal(before.Id, await pending.ConfigureAwait(true));
            finish = DateTime.UtcNow;
            Assert.Equal(Token, Assert.Single(saves.Tokens));
            var tracked = Assert.Single(db.ChangeTracker.Entries<BillingPlan>()).Entity;
            if (prior is not null)
            {
                Assert.Same(prior, tracked);
                AssertRates(before.Rates, oldRates!);
            }

            rates.Clear();
            rates[QuotaResource.ApiCalls] = 99m;
            Verify(tracked);
        }

        await using var read = store.Open();
        Assert.Equal(2, await read.Plans.CountAsync(Token));
        Verify(await read.Plans.SingleAsync(p => p.Id == before.Id, Token));
        other.AssertUnchanged(await read.Plans.SingleAsync(p => p.Id == other.Id, Token));

        void Verify(BillingPlan plan)
        {
            before.AssertIdentity(plan);
            Assert.Equal(command.Name, plan.Name);
            Assert.Equal(5.6123m, plan.MonthlyBasePrice.Amount);
            Assert.Equal(interval, plan.Interval);
            Assert.Equal(annual, plan.AnnualPrice?.Amount);
            Assert.Equal(annual.HasValue ? before.Currency : null, plan.AnnualPrice?.Currency);
            Assert.Equal(inactive ? 12 : 1, plan.TermMonths);
            Assert.Equal(annual ?? 5.6123m, plan.TermPrice.Amount);
            Assert.Equal(before.Currency, plan.TermPrice.Currency);
            AssertRates(expectedRates, plan.OverageRates);
            Assert.Equal(0m, plan.GetOverageRate(QuotaResource.ApiCalls));
            Assert.Equal(0.00123456m, plan.GetOverageRate(QuotaResource.ActiveFeatureFlags));
            AssertStamp(plan, start, finish);
        }
    }

    [Theory]
    [InlineData("omitted")]
    [InlineData("null")]
    [InlineData("empty")]
    public async Task Unspecified_terms_reset_to_monthly_and_clear_prices_and_rates(string mode)
    {
        var store = await Store.SeedAsync();
        var before = store.Active;
        Assert.Equal(PlanInterval.Yearly, before.Interval);
        Assert.NotNull(before.Annual);
        Assert.NotEmpty(before.Rates);
        var command = mode switch
        {
            "omitted" => new UpdatePlanCommand(before.Id, "Free", 0m),
            "null" => new UpdatePlanCommand(before.Id, "Free", 0m, OverageRates: null),
            "empty" => new UpdatePlanCommand(before.Id, "Free", 0m, new Dictionary<QuotaResource, decimal>()),
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        await using (var db = store.Open())
        {
            Assert.Equal(before.Id, await new UpdatePlanCommandHandler(db).Handle(command, Token));
        }

        await using var read = store.Open();
        var plan = await read.Plans.SingleAsync(p => p.Id == before.Id, Token);
        before.AssertIdentity(plan);
        Assert.Equal(PlanInterval.Monthly, plan.Interval);
        Assert.Null(plan.AnnualPrice);
        Assert.Equal(0m, plan.MonthlyBasePrice.Amount);
        Assert.Equal(1, plan.TermMonths);
        Assert.Equal(0m, plan.TermPrice.Amount);
        Assert.Empty(plan.OverageRates);
        Assert.Equal(0m, plan.GetOverageRate(QuotaResource.Users));
    }

    [Theory]
    [InlineData(PlanInterval.Monthly, true)]
    [InlineData(PlanInterval.Yearly, true)]
    [InlineData(PlanInterval.Yearly, false)]
    public async Task Distinguishes_stored_zero_from_absent_annual_amount_and_replaces_all_rates(
        PlanInterval interval, bool hasAnnual)
    {
        var store = await Store.SeedAsync();
        var before = store.Active;
        var rates = new Dictionary<QuotaResource, decimal>
        {
            [QuotaResource.ApiCalls] = 0.000001m,
            [QuotaResource.StorageBytes] = 0.987654m,
            [QuotaResource.Users] = 3.56m,
            [QuotaResource.ActiveFeatureFlags] = 4m
        };
        decimal? annual = hasAnnual ? 0m : null;
        var command = new UpdatePlanCommand(before.Id, "Metered", 12.3456m, rates, interval, annual);
        await using (var db = store.Open())
        {
            Assert.Equal(before.Id, await new UpdatePlanCommandHandler(db).Handle(command, Token));
        }

        await using var read = store.Open();
        var plan = await read.Plans.SingleAsync(p => p.Id == before.Id, Token);
        Assert.Equal(annual, plan.AnnualPrice?.Amount);
        Assert.Equal(hasAnnual ? before.Currency : null, plan.AnnualPrice?.Currency);
        Assert.Equal(interval, plan.Interval);
        Assert.Equal(interval == PlanInterval.Monthly ? 1 : 12, plan.TermMonths);
        Assert.Equal(interval == PlanInterval.Monthly ? 12.3456m : annual ?? 148.1472m, plan.TermPrice.Amount);
        Assert.Equal(before.Currency, plan.TermPrice.Currency);
        AssertRates(rates, plan.OverageRates);
    }

    [Fact]
    public async Task Direct_call_currently_accepts_signed_rates_and_unknown_numeric_keys()
    {
        // Compatibility evidence only. Whether to allow either input is a separate policy decision.
        var store = await Store.SeedAsync();
        var rates = new Dictionary<QuotaResource, decimal>
        {
            [QuotaResource.ApiCalls] = -1.123456789m,
            [(QuotaResource)876] = 2.25m
        };
        var command = new UpdatePlanCommand(store.Active.Id, "Legacy", 1.123456m, rates);
        Assert.True((await new UpdatePlanCommandValidator().ValidateAsync(command, Token)).IsValid);
        await using (var db = store.Open())
        {
            Assert.Equal(command.PlanId, await new UpdatePlanCommandHandler(db).Handle(command, Token));
            var plan = Assert.Single(db.ChangeTracker.Entries<BillingPlan>()).Entity;
            Assert.Equal(1.123456m, plan.MonthlyBasePrice.Amount);
            AssertRates(rates, plan.OverageRates);
        }

        await using var read = store.Open();
        AssertRates(rates, (await read.Plans.SingleAsync(p => p.Id == command.PlanId, Token)).OverageRates);
    }

    [Fact]
    public async Task Repeating_equal_terms_still_stamps_and_saves_even_when_save_reports_zero()
    {
        var store = await Store.SeedAsync();
        var before = store.Active;
        var command = new UpdatePlanCommand(before.Id, before.Name, before.Monthly, before.Rates,
            before.Interval, before.Annual);
        var saves = new SaveProbe { ReportZero = true };
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var start = DateTime.UtcNow;
            await using (var db = store.Open(saves))
            {
                Assert.Equal(before.Id, await new UpdatePlanCommandHandler(db).Handle(command, Token));
            }

            var finish = DateTime.UtcNow;
            await using var read = store.Open();
            var plan = await read.Plans.SingleAsync(p => p.Id == before.Id, Token);
            before.AssertTerms(plan);
            AssertStamp(plan, start, finish);
            Assert.Equal(attempt + 1, saves.Tokens.Count);
            Assert.Equal(Token, saves.Tokens[attempt]);
        }
    }

    [Fact]
    public async Task Null_command_precedes_cancellation_and_database_access()
    {
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await cancelled.CancelAsync();
        var handler = new UpdatePlanCommandHandler(null!);
        await Assert.ThrowsAsync<ArgumentNullException>("command",
            async () => await handler.Handle(null!, cancelled.Token).ConfigureAwait(true));
        await Assert.ThrowsAsync<NullReferenceException>(
            () => handler.Handle(new UpdatePlanCommand(Guid.NewGuid(), "Valid", 12m), Token).AsTask());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Missing_row_precedes_domain_validation_and_preserves_localization_metadata(bool emptyId)
    {
        var store = await Store.SeedAsync();
        var missing = emptyId ? Guid.Empty : Guid.NewGuid();
        var command = new UpdatePlanCommand(missing, null!, -1m, AnnualPrice: -2m);
        var saves = new SaveProbe();
        await using (var db = store.Open(saves))
        {
            var error = await Assert.ThrowsAsync<NotFoundException>(
                () => new UpdatePlanCommandHandler(db).Handle(command, Token).AsTask());
            AssertMissing(error, missing);
            Assert.Empty(saves.Tokens);
            Assert.Empty(db.ChangeTracker.Entries<BillingPlan>());
        }

        await store.AssertOriginalAsync();
    }

    [Fact]
    public async Task Local_addition_alone_is_not_a_persisted_plan()
    {
        var store = await Store.SeedAsync();
        var local = BillingPlan.Create("local", "Pending", "CHF", 3m);
        var original = Snapshot.Read(local);
        var saves = new SaveProbe();
        await using (var db = store.Open(saves))
        {
            db.Plans.Add(local);
            var command = new UpdatePlanCommand(local.Id, "Changed", 1m);
            var error = await Assert.ThrowsAsync<NotFoundException>(
                () => new UpdatePlanCommandHandler(db).Handle(command, Token).AsTask());
            AssertMissing(error, local.Id);
            original.AssertUnchanged(local);
            Assert.Equal(EntityState.Added, db.Entry(local).State);
            Assert.Empty(saves.Tokens);
        }

        await store.AssertOriginalAsync();
    }

    [Theory]
    [InlineData(null, -1, -1, typeof(ArgumentNullException), "name", null)]
    [InlineData("", -1, -1, typeof(ArgumentException), "name", null)]
    [InlineData(" \t ", -1, -1, typeof(ArgumentException), "name", null)]
    [InlineData("New", -1, -1, typeof(ArgumentOutOfRangeException), "monthlyBasePrice",
        "Price cannot be negative.")]
    [InlineData("New", 0, -1, typeof(ArgumentOutOfRangeException), "annualPrice",
        "Annual price cannot be negative.")]
    public async Task Domain_guards_reject_invalid_terms_in_order_without_mutating_the_plan(
        string? name, int monthly, int annual, Type errorType, string parameter, string? diagnostic)
    {
        var store = await Store.SeedAsync();
        var command = new UpdatePlanCommand(store.Active.Id, name!, monthly,
            new Dictionary<QuotaResource, decimal> { [QuotaResource.Users] = 99m },
            PlanInterval.Monthly, annual);
        var saves = new SaveProbe();
        await using (var db = store.Open(saves))
        {
            var tracked = await db.Plans.SingleAsync(p => p.Id == command.PlanId, Token);
            var error = await Assert.ThrowsAsync(errorType,
                () => new UpdatePlanCommandHandler(db).Handle(command, Token).AsTask());
            var argument = Assert.IsAssignableFrom<ArgumentException>(error);
            Assert.Equal(parameter, argument.ParamName);
            if (diagnostic is not null)
            {
                Assert.StartsWith(diagnostic, argument.Message, StringComparison.Ordinal);
            }

            store.Active.AssertUnchanged(tracked);
            Assert.False(db.ChangeTracker.HasChanges());
            Assert.Empty(saves.Tokens);
        }

        await store.AssertOriginalAsync();
    }

    [Fact]
    public async Task An_enumeration_error_leaves_previous_terms_and_timestamp_intact()
    {
        var store = await Store.SeedAsync();
        var fault = new InvalidOperationException("Rate collection enumeration failed.");
        var command = new UpdatePlanCommand(store.Active.Id, "Changed", 99m, new BrokenRates(fault));
        var saves = new SaveProbe();
        await using (var db = store.Open(saves))
        {
            var tracked = await db.Plans.SingleAsync(p => p.Id == command.PlanId, Token);
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => new UpdatePlanCommandHandler(db).Handle(command, Token).AsTask());
            Assert.Same(fault, error);
            store.Active.AssertUnchanged(tracked);
            Assert.False(db.ChangeTracker.HasChanges());
            Assert.Empty(saves.Tokens);
        }

        await store.AssertOriginalAsync();
    }

    [Fact]
    public async Task Cancelled_lookup_does_not_mutate_a_tracked_row_or_attempt_a_save()
    {
        var store = await Store.SeedAsync();
        var saves = new SaveProbe();
        using var cancelled = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await using (var db = store.Open(saves))
        {
            var tracked = await db.Plans.SingleAsync(p => p.Id == store.Active.Id, Token);
            var command = new UpdatePlanCommand(tracked.Id, "Changed", 77m);
            await cancelled.CancelAsync();
            var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => new UpdatePlanCommandHandler(db).Handle(command, cancelled.Token).AsTask());
            Assert.Equal(cancelled.Token, error.CancellationToken);
            store.Active.AssertUnchanged(tracked);
            Assert.Empty(saves.Tokens);
        }

        await store.AssertOriginalAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Failure_before_persistence_propagates_without_retry_or_durable_mutation(bool cancel)
    {
        var store = await Store.SeedAsync();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var fault = new InvalidOperationException("Save failed.");
        var saves = new SaveProbe { BeforeWrite = cancel ? source.Cancel : () => throw fault };
        var command = new UpdatePlanCommand(store.Inactive.Id, "Changed", 87m);
        await using (var db = store.Open(saves))
        {
            var handler = new UpdatePlanCommandHandler(db);
            if (cancel)
            {
                var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                    async () => await handler.Handle(command, source.Token).ConfigureAwait(true));
                Assert.Equal(source.Token, error.CancellationToken);
            }
            else
            {
                var error = await Assert.ThrowsAsync<InvalidOperationException>(
                    async () => await handler.Handle(command, source.Token).ConfigureAwait(true));
                Assert.Same(fault, error);
            }

            Assert.Equal(source.Token, Assert.Single(saves.Tokens));
        }

        await store.AssertOriginalAsync();
    }

    [Fact]
    public async Task An_error_after_the_write_is_propagated_even_when_the_new_terms_are_already_stored()
    {
        var store = await Store.SeedAsync();
        var fault = new InvalidOperationException("Save result unavailable.");
        var saves = new SaveProbe { AfterWrite = () => throw fault };
        var command = new UpdatePlanCommand(store.Active.Id, "Revised", 16.25m);
        await using (var db = store.Open(saves))
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(
                () => new UpdatePlanCommandHandler(db).Handle(command, Token).AsTask());
            Assert.Same(fault, error);
            Assert.Equal(Token, Assert.Single(saves.Tokens));
        }

        await using var read = store.Open();
        var plan = await read.Plans.SingleAsync(p => p.Id == command.PlanId, Token);
        store.Active.AssertIdentity(plan);
        Assert.Equal(command.Name, plan.Name);
        Assert.Equal(command.MonthlyBasePrice, plan.MonthlyBasePrice.Amount);
        Assert.Null(plan.AnnualPrice);
        Assert.Empty(plan.OverageRates);
        store.Inactive.AssertUnchanged(await read.Plans.SingleAsync(p => p.Id == store.Inactive.Id, Token));
    }

    [Fact]
    public async Task Lookup_uses_the_database_id_and_original_token_and_propagates_the_provider_failure()
    {
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var read = new ReadProbe();
        var saves = new SaveProbe();
        var options = new DbContextOptionsBuilder<BillingDbContext>()
            .UseNpgsql("Host=unused.invalid;Database=plan_contract;Pooling=false")
            .AddInterceptors(new PreventConnection(), read, saves)
            .Options;
        var db = new BillingDbContext(options);
        await using var disposal = db.ConfigureAwait(true);
        var command = new UpdatePlanCommand(Guid.NewGuid(), "Changed", 7m);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new UpdatePlanCommandHandler(db).Handle(command, source.Token).AsTask());
        Assert.Same(read.Failure, error);
        Assert.Equal(source.Token, Assert.Single(read.Tokens));
        Assert.Contains("Plans", read.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(@"(?i)\bWHERE\s+\(?\s*[\w""]+\.""?Id""?\s*=\s*@", read.Sql);
        Assert.DoesNotContain("IsActive", read.Sql[read.Sql.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase)..],
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(command.PlanId, Assert.IsType<Guid>(Assert.Single(read.Parameters)));
        Assert.Empty(db.ChangeTracker.Entries<BillingPlan>());
        Assert.Empty(saves.Tokens);
    }

    [Fact]
    public async Task Validator_reports_field_order_and_accepts_boundary_values_before_handler_dispatch()
    {
        var validator = new UpdatePlanCommandValidator();
        var invalid = new UpdatePlanCommand(Guid.Empty, "  ", -0.01m,
            Interval: (PlanInterval)17, AnnualPrice: -0.01m);
        var result = await validator.ValidateAsync(invalid, Token);
        Assert.Equal(new[] { "PlanId", "Name", "MonthlyBasePrice", "Interval", "AnnualPrice" },
            result.Errors.Select(error => error.PropertyName));
        var valid = new UpdatePlanCommand(Guid.NewGuid(), new string('x', 128), 0m,
            Interval: PlanInterval.Monthly, AnnualPrice: 0m);
        Assert.True((await validator.ValidateAsync(valid, Token)).IsValid);
        var yearly = valid with { AnnualPrice = null, Interval = PlanInterval.Yearly };
        Assert.True((await validator.ValidateAsync(yearly, Token)).IsValid);
        var longName = await validator.ValidateAsync(valid with { Name = new string('x', 129) }, Token);
        Assert.Equal("Name", Assert.Single(longName.Errors).PropertyName);
        var invalidForUnknownPlan = await validator.ValidateAsync(valid with { AnnualPrice = -0.01m }, Token);
        Assert.Equal("AnnualPrice", Assert.Single(invalidForUnknownPlan.Errors).PropertyName);
    }

    [Fact]
    public async Task Update_route_requires_an_authenticated_caller_and_explicit_management_permission()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Services.AddApiVersioning();
        // Allow the endpoint factory to identify injected services while inspecting metadata only.
        builder.Services.AddSingleton<IMediator>(_ => throw new InvalidOperationException("Unexpected dispatch."));
        var app = builder.Build();
        await using var disposal = app.ConfigureAwait(true);
        IEndpointRouteBuilder endpoints = app;
        new BillingModule().MapEndpoints(endpoints);
        var routes = endpoints.DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>();
        var route = Assert.Single(routes,
            item => item.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName == "UpdateBillingPlan");
        Assert.Equal("api/v{version:apiVersion}/billing/plans/{planId:guid}", route.RoutePattern.RawText?.TrimStart('/'));
        var versions = route.Metadata.GetMetadata<ApiVersionMetadata>();
        Assert.NotNull(versions);
        Assert.True(versions.IsMappedTo(new ApiVersion(1, 0)));
        Assert.Equal("Update a billing plan", route.Metadata.GetMetadata<IEndpointSummaryMetadata>()?.Summary);
        var methods = route.Metadata.GetMetadata<IHttpMethodMetadata>();
        Assert.NotNull(methods);
        Assert.Equal("PUT", Assert.Single(methods.HttpMethods));
        Assert.NotNull(route.Metadata.GetMetadata<IAuthorizeData>());
        Assert.Null(route.Metadata.GetMetadata<IAllowAnonymous>());
        var requirement = route.Metadata.GetMetadata<RequiredPermissionAttribute>();
        Assert.NotNull(requirement);
        Assert.Equal("Permissions.Billing.Manage", BillingPermissions.Manage);
        Assert.Equal(BillingPermissions.Manage, Assert.Single(requirement.RequiredPermissions));
    }

    private static void AssertMissing(NotFoundException error, Guid id)
    {
        Assert.Equal(HttpStatusCode.NotFound, error.StatusCode);
        Assert.Empty(error.ErrorMessages);
        Assert.Equal("Billing.PlanNotFound", error.MessageKey);
        Assert.Equal(typeof(BillingResources), error.ResourceSource);
        Assert.Equal(id, Assert.IsType<Guid>(Assert.Single(error.MessageArgs)));
        Assert.Equal($"Plan {id} not found.", error.Message);
    }

    private static void AssertStamp(BillingPlan plan, DateTime start, DateTime finish)
    {
        Assert.NotNull(plan.UpdatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, plan.UpdatedAtUtc.Value.Kind);
        Assert.InRange(plan.UpdatedAtUtc.Value, start, finish);
    }

    private static void AssertRates(IReadOnlyDictionary<QuotaResource, decimal> expected,
        IReadOnlyDictionary<QuotaResource, decimal> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        foreach (var (resource, amount) in expected)
        {
            Assert.True(actual.TryGetValue(resource, out var actualAmount), $"Missing {resource} rate.");
            Assert.Equal(amount, actualAmount);
        }
    }

    private sealed record Snapshot(Guid Id, string Key, string Currency, DateTime Created, bool Active,
        string Name, decimal Monthly, PlanInterval Interval, decimal? Annual,
        IReadOnlyDictionary<QuotaResource, decimal> Rates, DateTime? Updated)
    {
        public static Snapshot Read(BillingPlan plan) => new(plan.Id, plan.Key, plan.Currency,
            plan.CreatedAtUtc, plan.IsActive, plan.Name, plan.MonthlyBasePrice.Amount,
            plan.Interval, plan.AnnualPrice?.Amount, new Dictionary<QuotaResource, decimal>(plan.OverageRates),
            plan.UpdatedAtUtc);

        public void AssertIdentity(BillingPlan plan)
        {
            Assert.Equal(Id, plan.Id);
            Assert.Equal(Key, plan.Key);
            Assert.Equal(Currency, plan.Currency);
            Assert.Equal(Currency, plan.MonthlyBasePrice.Currency);
            Assert.Equal(Created, plan.CreatedAtUtc);
            Assert.Equal(Active, plan.IsActive);
        }

        public void AssertTerms(BillingPlan plan)
        {
            AssertIdentity(plan);
            Assert.Equal(Name, plan.Name);
            Assert.Equal(Monthly, plan.MonthlyBasePrice.Amount);
            Assert.Equal(Interval, plan.Interval);
            Assert.Equal(Annual, plan.AnnualPrice?.Amount);
            Assert.Equal(Annual.HasValue ? Currency : null, plan.AnnualPrice?.Currency);
            AssertRates(Rates, plan.OverageRates);
        }

        public void AssertUnchanged(BillingPlan plan)
        {
            AssertTerms(plan);
            Assert.Equal(Updated, plan.UpdatedAtUtc);
        }
    }

    private sealed class Store
    {
        private readonly InMemoryDatabaseRoot root = new();
        private readonly string database = Guid.NewGuid().ToString("N");

        public required Snapshot Active { get; init; }
        public required Snapshot Inactive { get; init; }

        public static async Task<Store> SeedAsync()
        {
            var rates = new Dictionary<QuotaResource, decimal>
            {
                [QuotaResource.Users] = 3.45m,
                [QuotaResource.ApiCalls] = 0.075m
            };
            var active = BillingPlan.Create("annual", "Starting plan", "nzd", 25.125m);
            active.Update("Annual", 26.125m, rates, PlanInterval.Yearly, 201.75m);
            var inactive = BillingPlan.Create("monthly", "Monthly", "sek", 17.25m, rates);
            inactive.Deactivate();
            Assert.True(active.IsActive);
            Assert.False(inactive.IsActive);
            Assert.Equal("NZD", active.Currency);
            Assert.Equal("SEK", inactive.Currency);
            var store = new Store { Active = Snapshot.Read(active), Inactive = Snapshot.Read(inactive) };
            var db = store.Open();
            await using var disposal = db.ConfigureAwait(false);
            db.Plans.AddRange(active, inactive);
            await db.SaveChangesAsync(Token).ConfigureAwait(false);
            return store;
        }

        public BillingDbContext Open(SaveProbe? saves = null, bool noTracking = false)
        {
            var builder = new DbContextOptionsBuilder<BillingDbContext>().UseInMemoryDatabase(database, root);
            if (noTracking)
            {
                builder.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
            }

            if (saves is not null)
            {
                builder.AddInterceptors(saves);
            }

            return new BillingDbContext(builder.Options);
        }

        public async Task AssertOriginalAsync()
        {
            var read = Open();
            await using var disposal = read.ConfigureAwait(false);
            Assert.Equal(2, await read.Plans.CountAsync(Token).ConfigureAwait(false));
            Active.AssertUnchanged(await read.Plans.SingleAsync(p => p.Id == Active.Id, Token).ConfigureAwait(false));
            Inactive.AssertUnchanged(await read.Plans.SingleAsync(p => p.Id == Inactive.Id, Token).ConfigureAwait(false));
        }
    }

    private sealed class SaveProbe : SaveChangesInterceptor
    {
        public List<CancellationToken> Tokens { get; } = [];
        public Action? BeforeWrite { get; init; }
        public Action? AfterWrite { get; init; }
        public bool ReportZero { get; init; }

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData,
            InterceptionResult<int> result) => throw new InvalidOperationException("Unexpected synchronous save.");

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Tokens.Add(cancellationToken);
            BeforeWrite?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            AfterWrite?.Invoke();
            return ValueTask.FromResult(ReportZero ? 0 : result);
        }
    }

    private sealed class PreventConnection : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result) =>
            throw new InvalidOperationException("Unexpected synchronous connection.");

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(InterceptionResult.Suppress());
    }

    private sealed class ReadProbe : DbCommandInterceptor
    {
        public InvalidOperationException Failure { get; } = new("Read failed before execution.");
        public List<CancellationToken> Tokens { get; } = [];
        public List<object?> Parameters { get; } = [];
        public string Sql { get; private set; } = "";

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Tokens.Add(cancellationToken);
            Sql = command.CommandText;
            Parameters.AddRange(command.Parameters.Cast<DbParameter>().Select(parameter => parameter.Value));
            throw Failure;
        }
    }

    private sealed class BrokenRates(Exception failure) : IReadOnlyDictionary<QuotaResource, decimal>
    {
        public int Count => 1;
        public IEnumerable<QuotaResource> Keys => [QuotaResource.ApiCalls];
        public IEnumerable<decimal> Values => throw failure;
        public decimal this[QuotaResource key] => throw failure;
        public bool ContainsKey(QuotaResource key) => key == QuotaResource.ApiCalls;
        public bool TryGetValue(QuotaResource key, out decimal value) => throw failure;
        public IEnumerator<KeyValuePair<QuotaResource, decimal>> GetEnumerator() => throw failure;
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
