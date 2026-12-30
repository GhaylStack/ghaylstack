using System.Data.Common;
using System.Diagnostics;
using System.Security.Claims;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Contracts.Authorization;
using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Contracts.v1.Plans;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using GhaylStack.Modules.Billing.Features.v1.Invoices.GetInvoicePdf;
using GhaylStack.Modules.Billing.Features.v1.Plans.GetPlans;
using GhaylStack.Modules.Billing.Mappings;
using GhaylStack.Modules.Billing.Services;
using Mediator;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.Extensions;
using Xunit;

namespace GhaylStack.Modules.Billing.Tests.Acceptance;

public sealed class BillingViewContractTests
{
    [Fact]
    public void Pdf_route_inherits_the_group_and_declares_only_the_download_and_missing_responses()
    {
        using var fixture = new PdfRoute();
        var route = fixture.Endpoint;
        Assert.Equal("/v1/billing/invoices/{invoiceId:guid}/pdf", route.RoutePattern.RawText);
        var metadata = route.Metadata;
        Assert.Contains(fixture.Marker, metadata);
        Assert.Equal(HttpMethods.Get, Assert.Single(metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods));
        Assert.Null(metadata.GetMetadata<IAcceptsMetadata>());
        Assert.Null(metadata.GetMetadata<IAllowAnonymous>());
        Assert.Single(metadata.GetOrderedMetadata<IAuthorizeData>());
        var permission = Assert.Single(metadata.GetOrderedMetadata<IRequiredPermissionMetadata>());
        Assert.Equal(BillingPermissions.View, Assert.Single(permission.RequiredPermissions));
        Assert.Equal("GetInvoicePdf", metadata.GetRequiredMetadata<IEndpointNameMetadata>().EndpointName);
        Assert.Equal("Download an invoice as a PDF", metadata.GetRequiredMetadata<IEndpointSummaryMetadata>().Summary);
        Assert.Null(metadata.GetMetadata<IEndpointDescriptionMetadata>());
        Assert.Collection(metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>(),
            ok =>
            {
                Assert.Equal(StatusCodes.Status200OK, ok.StatusCode);
                Assert.Equal("application/pdf", Assert.Single(ok.ContentTypes));
            },
            missing => Assert.Equal(StatusCodes.Status404NotFound, missing.StatusCode));
    }

    [Fact]
    public async Task Pdf_rejects_malformed_ids_and_challenges_anonymous_requests_before_dispatch()
    {
        using var fixture = new PdfRoute();
        var malformed = fixture.Request("not-a-guid", CancellationToken.None);
        await fixture.Pipeline(malformed);
        Assert.Equal(StatusCodes.Status404NotFound, malformed.Response.StatusCode);
        Assert.Null(malformed.GetEndpoint());
        var anonymous = fixture.Request(Guid.NewGuid().ToString("D"), CancellationToken.None);
        await fixture.Pipeline(anonymous);
        var match = Assert.IsType<RouteEndpoint>(anonymous.GetEndpoint());
        Assert.Contains(fixture.Marker, match.Metadata);
        await fixture.Authentication.Received(1).ChallengeAsync(anonymous, null, null);
        Assert.Empty(fixture.Mediator.ReceivedCalls());
    }

    [Fact]
    public async Task Pdf_download_preserves_the_payload_filename_and_file_defaults()
    {
        using var fixture = new PdfRoute();
        using var request = new CancellationTokenSource();
        var id = Guid.NewGuid();
        byte[] content = [37, 80, 68, 70, 0, 255, 128, 10, 13];
        const string name = "invoice 024 بالعربية.pdf";
        fixture.Dispatch(ValueTask.FromResult(new InvoicePdfResult(content, name)));
        var context = fixture.Request(id.ToString("D"), request.Token);
        context.Request.Headers.Range = "bytes=1-3";
        await fixture.Invoke(context);

        var headers = context.Response.GetTypedHeaders();
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Equal("application/pdf", context.Response.ContentType);
        Assert.Equal(content.LongLength, context.Response.ContentLength);
        Assert.Equal("attachment", headers.ContentDisposition?.DispositionType.Value);
        Assert.Equal(name, headers.ContentDisposition?.FileNameStar.Value);
        Assert.Null(headers.LastModified);
        Assert.Null(headers.ETag);
        Assert.False(context.Response.Headers.ContainsKey("Accept-Ranges"));
        Assert.Equal(content, Assert.IsType<MemoryStream>(context.Response.Body).ToArray());
        await fixture.VerifySingleQuery(id, request.Token);
    }

    [Fact]
    public async Task Pdf_fault_leaves_error_mapping_to_the_calling_pipeline()
    {
        using var fixture = new PdfRoute();
        using var request = new CancellationTokenSource();
        var failure = new InvalidOperationException("Renderer failed");
        var id = Guid.NewGuid();
        fixture.Dispatch(ValueTask.FromException<InvoicePdfResult>(failure));
        var context = fixture.Request(id.ToString("D"), request.Token);
        Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Invoke(context)));
        Assert.Empty(context.Response.Headers);
        Assert.Equal(0, context.Response.Body.Length);
        await fixture.VerifySingleQuery(id, request.Token);
    }

    [Fact]
    public async Task Pdf_propagates_request_cancellation_without_writing_a_download()
    {
        using var fixture = new PdfRoute();
        using var request = new CancellationTokenSource();
        var id = Guid.NewGuid();
        await request.CancelAsync();
        fixture.Dispatch(ValueTask.FromCanceled<InvoicePdfResult>(request.Token));
        var context = fixture.Request(id.ToString("D"), request.Token);
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Invoke(context));
        Assert.Equal(request.Token, failure.CancellationToken);
        Assert.Equal(0, context.Response.Body.Length);
        await fixture.VerifySingleQuery(id, request.Token);
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("root")]
    public async Task Pdf_handler_renders_for_the_owner_and_exact_root(string caller)
    {
        using var db = NewDatabase();
        using var request = new CancellationTokenSource();
        var invoice = Invoice.CreateDraft("owner", "INV-2024-02", 2024, 2, "OMR");
        db.Add(invoice);
        await db.SaveChangesAsync(request.Token);
        db.ChangeTracker.Clear();
        byte[] content = [37, 80, 68, 70, 0, 10];
        var renderer = new RecordingRenderer(content);
        var handler = new GetInvoicePdfQueryHandler(db, Caller(caller), renderer);
        var result = await handler.Handle(new GetInvoicePdfQuery(invoice.Id), request.Token);
        Assert.Equal(content, result.Content);
        Assert.Equal("INV-2024-02.pdf", result.FileName);
        var call = Assert.Single(renderer.Calls);
        Assert.True(call.Asynchronous);
        Assert.Equal(request.Token, call.Token);
        Assert.Equal(invoice.Id, call.Invoice.Id);
        Assert.Equal("owner", call.Invoice.TenantId);
        Assert.Equal("INV-2024-02", call.Invoice.InvoiceNumber);
        Assert.Equal(2024, call.Invoice.PeriodYear);
        Assert.Equal(2, call.Invoice.PeriodMonth);
        Assert.Equal("OMR", call.Invoice.Currency);
    }

    [Theory]
    [InlineData("other")]
    [InlineData("Root")]
    public async Task Pdf_foreign_and_missing_invoices_have_the_same_failure_without_rendering(string caller)
    {
        using var db = NewDatabase();
        var token = TestContext.Current.CancellationToken;
        var invoice = Invoice.CreateDraft("owner", "INV-2024-02", 2024, 2, "OMR");
        db.Add(invoice);
        await db.SaveChangesAsync(token);
        db.ChangeTracker.Clear();
        var renderer = new RecordingRenderer([]);
        var handler = new GetInvoicePdfQueryHandler(db, Caller(caller), renderer);
        foreach (var id in new[] { invoice.Id, Guid.NewGuid() })
        {
            var failure = await Assert.ThrowsAsync<NotFoundException>(
                () => handler.Handle(new GetInvoicePdfQuery(id), token).AsTask());
            Assert.Equal("Billing.InvoiceNotFound", failure.MessageKey);
        }
        Assert.Empty(renderer.Calls);
    }

    [Fact]
    public async Task Pdf_requires_tenant_context_even_for_a_missing_invoice()
    {
        using var db = NewDatabase();
        var renderer = new RecordingRenderer([]);
        var handler = new GetInvoicePdfQueryHandler(db, Caller(null), renderer);
        var failure = await Assert.ThrowsAsync<UnauthorizedException>(
            () => handler.Handle(new GetInvoicePdfQuery(Guid.NewGuid()), TestContext.Current.CancellationToken).AsTask());
        Assert.Equal("Error.TenantContextRequired", failure.MessageKey);
        Assert.Empty(renderer.Calls);
    }

    private sealed class RecordingRenderer(byte[] content) : IInvoicePdfRenderer
    {
        public List<(InvoiceDto Invoice, bool Asynchronous, CancellationToken Token)> Calls { get; } = [];

        public byte[] Render(InvoiceDto invoice)
        {
            Calls.Add((invoice, false, CancellationToken.None));
            return content.ToArray();
        }

        public Task<byte[]> RenderAsync(InvoiceDto invoice, CancellationToken cancellationToken = default)
        {
            Calls.Add((invoice, true, cancellationToken));
            return Task.FromResult(content.ToArray());
        }
    }

    private static IMultiTenantContextAccessor<AppTenantInfo> Caller(string? tenant)
    {
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.TenantInfo.Returns(tenant is null ? null : new AppTenantInfo(tenant, tenant));
        return accessor;
    }

    [Fact]
    public void Wallet_history_rejects_wrong_owners_before_limiting_and_keeps_the_original_balance()
    {
        using var db = NewDatabase();
        var wallet = Wallet.Create("Org-A", "OMR");
        var oldest = wallet.Credit(new Money(20m, "OMR"), WalletTransactionKind.Topup, "Deposit", null);
        var debit = wallet.Debit(new Money(1.125m, "OMR"), WalletTransactionKind.MessageCharge, "رسالة", "ref-02");
        var otherWallet = wallet.Credit(new Money(4m, "OMR"), WalletTransactionKind.Adjustment, "Wrong wallet", null);
        var otherTenant = wallet.Credit(new Money(5m, "OMR"), WalletTransactionKind.Topup, "Wrong tenant", null);
        var instant = new DateTime(2024, 2, 29, 23, 59, 59, DateTimeKind.Utc);
        db.Entry(oldest).Property(t => t.CreatedAtUtc).CurrentValue = instant.AddTicks(-1);
        db.Entry(debit).Property(t => t.CreatedAtUtc).CurrentValue = instant;
        db.Entry(otherWallet).Property(t => t.CreatedAtUtc).CurrentValue = instant.AddTicks(1);
        db.Entry(otherTenant).Property(t => t.CreatedAtUtc).CurrentValue = instant.AddTicks(2);
        db.Entry(otherWallet).Property(t => t.WalletId).CurrentValue = Guid.NewGuid();
        db.Entry(otherTenant).Property(t => t.TenantId).CurrentValue = "org-a";

        var before = wallet.Transactions.ToArray();
        var expectedBalance = wallet.Balance.Amount;
        var dto = wallet.ToDto(1);

        Assert.Equal(wallet.Id, dto.Id);
        Assert.Equal("Org-A", dto.TenantId);
        Assert.Equal("OMR", dto.Currency);
        Assert.Equal(expectedBalance, dto.Balance);
        Assert.Equal(wallet.Status.ToString(), dto.Status);
        Assert.Equal(wallet.CreatedAtUtc, dto.CreatedAtUtc);
        Assert.True(dto.SupportsCurrencyAwareTopups);
        var recent = Assert.Single(Assert.IsType<WalletTransactionDto[]>(dto.RecentTransactions));
        Assert.Equal(new WalletTransactionDto(debit.Id, -1.125m, "MessageCharge", "رسالة", "ref-02", instant), recent);
        Assert.Equal(DateTimeKind.Utc, recent.CreatedAtUtc.Kind);
        Assert.Equal([debit.Id, oldest.Id], wallet.ToDto(100).RecentTransactions.Select(t => t.Id));
        Assert.Equal(before, wallet.Transactions);
        Assert.Equal(expectedBalance, wallet.Balance.Amount);
        Assert.Equal(new WalletTransactionDto(oldest.Id, 20m, "Topup", "Deposit", null, instant.AddTicks(-1)),
            oldest.ToDto());
        db.Entry(debit).Property(t => t.CreatedAtUtc).CurrentValue = instant.AddDays(1);
        Assert.Equal(instant, recent.CreatedAtUtc);
    }

    [Fact]
    public void Wallet_with_only_ineligible_entries_returns_an_empty_snapshot()
    {
        using var db = NewDatabase();
        var wallet = Wallet.Create("Owner", "USD");
        var item = wallet.Credit(new Money(25m, "USD"), WalletTransactionKind.Topup, "Credit", null);
        db.Entry(item).Property(t => t.TenantId).CurrentValue = "Owner ";
        var result = wallet.ToDto();
        Assert.Empty(Assert.IsType<WalletTransactionDto[]>(result.RecentTransactions));
        Assert.Equal(25m, result.Balance);
        Assert.True(result.SupportsCurrencyAwareTopups);
        Assert.Same(item, Assert.Single(wallet.Transactions));
    }

    [Fact]
    public void Wallet_history_breaks_timestamp_ties_by_descending_guid_and_preserves_complete_ties()
    {
        using var db = NewDatabase();
        var wallet = Wallet.Create("Owner", "USD");
        var when = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var smaller = new Guid("00000001-0000-0000-0000-000000000000");
        var larger = new Guid("ffffffff-0000-0000-0000-000000000000");
        void Add(string label, Guid id, DateTime at)
        {
            var item = wallet.Credit(new Money(1m, "USD"), WalletTransactionKind.Topup, label, null);
            db.Entry(item).Property(t => t.Id).CurrentValue = id;
            db.Entry(item).Property(t => t.CreatedAtUtc).CurrentValue = at;
        }

        Add("small", smaller, when);
        Add("first tied", larger, when);
        Add("latest", Guid.Empty, when.AddTicks(1));
        Add("second tied", larger, when);
        var rows = wallet.ToDto().RecentTransactions;
        Assert.Equal(["latest", "first tied", "second tied", "small"], rows.Select(t => t.Description));
        Assert.Equal(["latest", "first tied"], wallet.ToDto(2).RecentTransactions.Select(t => t.Description));
    }

    [Fact]
    public void Wallet_history_has_a_default_of_ten_no_extra_cap_and_no_deferred_reads()
    {
        using var db = NewDatabase();
        var wallet = Wallet.Create("Owner", "USD");
        var empty = wallet.ToDto();
        Assert.True(empty.SupportsCurrencyAwareTopups);
        Assert.Empty(Assert.IsType<WalletTransactionDto[]>(empty.RecentTransactions));
        var ids = new List<Guid>();
        for (var index = 0; index < 103; index++)
        {
            var item = wallet.Credit(new Money(1m, "USD"), WalletTransactionKind.Topup, "Credit", null);
            db.Entry(item).Property(t => t.CreatedAtUtc).CurrentValue = DateTime.UnixEpoch.AddTicks(index);
            ids.Insert(0, item.Id);
        }

        Assert.Empty(empty.RecentTransactions);
        Assert.Equal(ids.Take(10), wallet.ToDto().RecentTransactions.Select(t => t.Id));
        Assert.Equal(ids, wallet.ToDto(int.MaxValue).RecentTransactions.Select(t => t.Id));
        Assert.Empty(Assert.IsType<WalletTransactionDto[]>(wallet.ToDto(0).RecentTransactions));
        Assert.Empty(Assert.IsType<WalletTransactionDto[]>(wallet.ToDto(int.MinValue).RecentTransactions));
    }

    [Fact]
    public void Topup_preserves_pending_nulls_and_invoiced_completed_and_rejected_values()
    {
        using var db = NewDatabase();
        var midnight = new DateTime(2024, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        var request = TopupRequest.Create("Owner", 42.125m, "OMR", "طلب شحن", "requester");
        db.Entry(request).Property(r => r.CreatedAtUtc).CurrentValue = midnight.AddTicks(-1);
        var pending = new TopupRequestDto(request.Id, "Owner", 42.125m, "OMR", "طلب شحن",
            "Pending", null, "requester", null, request.CreatedAtUtc, null, null);
        Assert.Equal(pending, request.ToDto());
        var invoice = Guid.NewGuid();
        request.MarkInvoiced(invoice, "Approved");
        db.Entry(request).Property(r => r.DecidedAtUtc).CurrentValue = midnight;
        var invoiced = pending with
        {
            InvoiceId = invoice, DecisionNote = "Approved", Status = "Invoiced", DecidedAtUtc = midnight
        };
        Assert.Equal(invoiced, request.ToDto());
        request.MarkCompleted();
        db.Entry(request).Property(r => r.CompletedAtUtc).CurrentValue = midnight.AddTicks(1);
        var completed = request.ToDto();
        Assert.Equal(invoiced with { Status = "Completed", CompletedAtUtc = midnight.AddTicks(1) }, completed);
        Assert.Equal(DateTimeKind.Utc, completed.CreatedAtUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, completed.DecidedAtUtc?.Kind);
        Assert.Equal(DateTimeKind.Utc, completed.CompletedAtUtc?.Kind);

        var declined = TopupRequest.Create("Other", 8m, "USD", null, null);
        declined.Reject("Declined");
        Assert.Equal(new TopupRequestDto(declined.Id, "Other", 8m, "USD", null, "Rejected",
            null, null, "Declined", declined.CreatedAtUtc, declined.DecidedAtUtc, null), declined.ToDto());
    }

    [Fact]
    public void Unknown_enum_values_keep_their_numeric_wire_text()
    {
        using var db = NewDatabase();
        var wallet = Wallet.Create("Owner", "USD");
        var item = wallet.Credit(new Money(1m, "USD"), WalletTransactionKind.Topup, "Credit", null);
        var topup = TopupRequest.Create("Owner", 1m, "USD", null, null);
        db.Entry(item).Property(t => t.Kind).CurrentValue = (WalletTransactionKind)91;
        db.Entry(wallet).Property(w => w.Status).CurrentValue = (WalletStatus)92;
        db.Entry(topup).Property(r => r.Status).CurrentValue = (TopupRequestStatus)93;
        Assert.Equal("91", item.ToDto().Kind);
        Assert.Equal("92", wallet.ToDto().Status);
        Assert.Equal("93", topup.ToDto().Status);
    }

    [Fact]
    public void Wallet_mappers_do_not_synthesize_records_for_null_receivers()
    {
        Assert.Throws<NullReferenceException>(() => WalletMappings.ToDto((Wallet)null!));
        Assert.Throws<NullReferenceException>(() => WalletMappings.ToDto((WalletTransaction)null!));
        Assert.Throws<NullReferenceException>(() => WalletMappings.ToDto((TopupRequest)null!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Plan_catalog_orders_by_key_filters_activity_and_preserves_stored_prices(bool all)
    {
        using var db = NewDatabase();
        var rates = new Dictionary<QuotaResource, decimal>
        {
            [QuotaResource.StorageBytes] = 0m,
            [QuotaResource.ApiCalls] = 0.0143m,
            [QuotaResource.Users] = 2.125m
        };
        var recurring = BillingPlan.Create("zulu", "First", "USD", 13.25m, interval: PlanInterval.Yearly);
        var inactive = BillingPlan.Create("middle", "Hidden", "USD", 0m);
        inactive.Deactivate();
        var prepaid = BillingPlan.Create("alpha", "آخر", "OMR", 9.875m, rates, PlanInterval.Yearly, 91.375m);
        var free = BillingPlan.Create("beta", "Zero", "USD", 0m, interval: PlanInterval.Yearly, annualPrice: 0m);
        db.Plans.AddRange(recurring, inactive, free, prepaid);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        db.ChangeTracker.Clear();

        var handler = new GetPlansQueryHandler(db);
        var query = all ? new GetPlansQuery(IncludeInactive: true) : new GetPlansQuery();
        var rows = await handler.Handle(query, CancellationToken.None);

        Assert.Empty(db.ChangeTracker.Entries());
        BillingPlan[] expected = all ? [prepaid, free, inactive, recurring] : [prepaid, free, recurring];
        Assert.Equal(expected.Select(p => p.Key), rows.Select(p => p.Key));
        foreach (var (plan, dto) in expected.Zip(rows))
        {
            Assert.Equal(plan.Id, dto.Id);
            Assert.Equal(plan.Name, dto.Name);
            Assert.Equal(plan.Currency, dto.Currency);
            Assert.Equal(plan.MonthlyBasePrice.Amount, dto.MonthlyBasePrice);
            Assert.Equal(plan.AnnualPrice?.Amount, dto.AnnualPrice);
            Assert.Equal(plan.Interval, dto.Interval);
            Assert.Equal(plan.IsActive, dto.IsActive);
            Assert.Equal(plan.OverageRates.Count, dto.OverageRates.Count);
            Assert.All(plan.OverageRates, rate => Assert.Equal(rate.Value, dto.OverageRates[rate.Key]));
        }
        Assert.Equal(rates.Count, rows[0].OverageRates.Count);
        Assert.Equal(0m, rows[1].AnnualPrice);
        Assert.Null(rows[^1].AnnualPrice);
    }

    [Fact]
    public async Task Empty_catalog_has_an_empty_result_and_null_query_is_an_async_argument_error()
    {
        using var db = NewDatabase();
        var handler = new GetPlansQueryHandler(db);
        Assert.Empty(await handler.Handle(new GetPlansQuery(), CancellationToken.None));
        var failure = handler.Handle(null!, CancellationToken.None).AsTask();
        await Assert.ThrowsAsync<ArgumentNullException>("query", () => failure);
    }

    [Fact]
    public async Task Plans_propagate_the_original_cancellation_token()
    {
        using var db = NewDatabase();
        using var request = new CancellationTokenSource();
        await request.CancelAsync();
        var handler = new GetPlansQueryHandler(db);
        var canceled = handler.Handle(new GetPlansQuery(), request.Token).AsTask();
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceled);
        Assert.Equal(request.Token, failure.CancellationToken);
    }

    [Fact]
    public async Task Plans_surface_database_failures_asynchronously()
    {
        var db = NewDatabase();
        var handler = new GetPlansQueryHandler(db);
        await db.DisposeAsync();
        var broken = handler.Handle(new GetPlansQuery(), CancellationToken.None).AsTask();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => broken);
    }

    [Fact]
    public async Task Npgsql_translates_the_active_filter_and_key_order_before_the_async_read()
    {
        var read = new StopBeforeRead();
        var options = new DbContextOptionsBuilder<BillingDbContext>()
            .UseNpgsql()
            .AddInterceptors(new NoConnection(), read)
            .Options;
        using var db = new BillingDbContext(options);
        using var request = new CancellationTokenSource();
        var pending = new GetPlansQueryHandler(db).Handle(new GetPlansQuery(), request.Token).AsTask();
        Assert.Same(read.Failure, await Assert.ThrowsAsync<InvalidOperationException>(() => pending));
        Assert.Equal(request.Token, read.Token);
        var sql = read.CommandText.Replace("\"", "", StringComparison.Ordinal)
            .Replace("_", "", StringComparison.Ordinal);
        Assert.Contains("WHERE", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("IsActive", sql[sql.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase)..],
            StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ORDER BY", sql, StringComparison.OrdinalIgnoreCase);
        var order = sql[sql.IndexOf("ORDER BY", StringComparison.OrdinalIgnoreCase)..];
        Assert.Contains(".Key", order, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DESC", order, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("LIMIT", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("OFFSET", sql, StringComparison.OrdinalIgnoreCase);
    }

    // No connection string is supplied. Both opening paths are intercepted before any I/O.
    private sealed class NoConnection : DbConnectionInterceptor
    {
        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result) => throw new InvalidOperationException("Unexpected synchronous query.");

        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection,
            ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(InterceptionResult.Suppress());
    }

    private sealed class StopBeforeRead : DbCommandInterceptor
    {
        public InvalidOperationException Failure { get; } = new("Command captured before execution.");
        public string CommandText { get; private set; } = string.Empty;
        public CancellationToken Token { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            CommandText = command.CommandText;
            Token = cancellationToken;
            return ValueTask.FromException<InterceptionResult<DbDataReader>>(Failure);
        }
    }

    private static BillingDbContext NewDatabase() => new(new DbContextOptionsBuilder<BillingDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options);

    private sealed class PdfRoute : IDisposable
    {
        private readonly ServiceProvider _services;
        public IMediator Mediator { get; } = Substitute.For<IMediator>();
        public IAuthenticationService Authentication { get; } = Substitute.For<IAuthenticationService>();
        public object Marker { get; } = new();
        public RouteEndpoint Endpoint { get; }
        public RequestDelegate Pipeline { get; }

        public PdfRoute()
        {
            var registrations = new ServiceCollection();
            registrations.AddSingleton(_ => new DiagnosticListener("BillingViewContractTests"));
            registrations.AddLogging();
            registrations.AddRouting();
            registrations.AddAuthentication();
            registrations.AddAuthorization();
            registrations.AddSingleton(Authentication);
            registrations.AddSingleton(Mediator);
            _services = registrations.BuildServiceProvider();
            var app = new ApplicationBuilder(_services);
            app.UseRouting();
            app.UseAuthorization();
            var sources = new List<EndpointDataSource>();
            app.UseEndpoints(routes =>
            {
                routes.MapGroup("/v1/billing").RequireAuthorization()
                    .MapGetInvoicePdfEndpoint().WithMetadata(Marker);
                sources.AddRange(routes.DataSources);
            });
            Endpoint = Assert.IsType<RouteEndpoint>(Assert.Single(sources.SelectMany(s => s.Endpoints)));
            Pipeline = app.Build();
        }

        public DefaultHttpContext Request(string value, CancellationToken token)
        {
            var context = new DefaultHttpContext { RequestServices = _services, RequestAborted = token };
            context.Request.Method = HttpMethods.Get;
            context.Request.Path = $"/v1/billing/invoices/{value}/pdf";
            context.Response.Body = new MemoryStream();
            return context;
        }

        public Task Invoke(HttpContext context)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity("Test"));
            return Pipeline(context);
        }

        public void Dispatch(ValueTask<InvoicePdfResult> response) =>
            Mediator.ReturnsForAll(response);

        public async Task VerifySingleQuery(Guid id, CancellationToken token)
        {
            Assert.Single(Mediator.ReceivedCalls());
            await Mediator.Received(1).Send(new GetInvoicePdfQuery(id), token).ConfigureAwait(false);
        }

        public void Dispose() => _services.Dispose();
    }
}
