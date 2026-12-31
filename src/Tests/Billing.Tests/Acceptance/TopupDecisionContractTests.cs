using System.Net;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Contracts.Events;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using GhaylStack.Modules.Billing.Features.v1.Wallets.ApproveTopupRequest;
using GhaylStack.Modules.Billing.Features.v1.Wallets.RejectTopupRequest;
using GhaylStack.Modules.Billing.Localization;
using GhaylStack.Modules.Billing.Services;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace GhaylStack.Billing.Tests.Acceptance;

public sealed class TopupDecisionContractTests : IAsyncLifetime
{
    private const string Owner = "tenant-north";
    private const string Root = MultitenancyConstants.Root.Id;
    private const string RequestNote = "  شحن الحساب  ";
    private const decimal Amount = 12.345m;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly Observations _observed = new();

    public async ValueTask InitializeAsync()
    {
        await _connection.OpenAsync(Token);
        await using var db = Open();
        await db.Database.EnsureCreatedAsync(Token);
    }

    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    // Callers are allowed to acquire the operation before awaiting it.
    // A synchronous throw here would bypass the caller's async error path.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Failure_timing_preserves_the_awaitable_boundary(bool approve)
    {
        var initial = await ChangesAsync();
        await using var db = Open();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await stop.CancelAsync();

        foreach (var reason in new[] { "missing-command", "missing-tenant", "cancelled" })
        {
            var tenant = Context(reason == "cancelled" ? Owner : null);
            var id = Guid.NewGuid();
            var approval = reason == "missing-command" ? null : new ApproveTopupRequestCommand(id, null);
            var rejection = reason == "missing-command" ? null : new RejectTopupRequestCommand(id, null);
            var task = approve
                ? new ApproveTopupRequestCommandHandler(db, Billing(db, tenant), tenant).Handle(approval!, stop.Token).AsTask()
                : new RejectTopupRequestCommandHandler(db, tenant).Handle(rejection!, stop.Token).AsTask();

            switch (reason)
            {
                case "missing-command":
                    await Assert.ThrowsAsync<ArgumentNullException>("command", () => task);
                    break;
                case "missing-tenant":
                    await Assert.ThrowsAsync<UnauthorizedException>(() => task);
                    break;
                default:
                    var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
                    Assert.Equal(stop.Token, cancellation.CancellationToken);
                    Assert.True(task.IsCanceled);
                    break;
            }
        }

        await AssertNoWritesAsync(initial);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \t ")]
    public async Task Command_and_tenant_are_required_before_cancellation_or_lookup(string? caller)
    {
        var initial = await ChangesAsync();
        await using var db = Open();
        var tenant = Context(caller);
        var approve = new ApproveTopupRequestCommandHandler(db, Billing(db, tenant), tenant);
        var reject = new RejectTopupRequestCommandHandler(db, tenant);
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await stopped.CancelAsync();
        await Assert.ThrowsAsync<ArgumentNullException>("command", async () => { _ = await approve.Handle(null!, stopped.Token); });
        await Assert.ThrowsAsync<ArgumentNullException>("command", async () => { _ = await reject.Handle(null!, stopped.Token); });
        var absent = Guid.NewGuid();
        foreach (var error in new[]
        {
            await Assert.ThrowsAsync<UnauthorizedException>(
                () => approve.Handle(new ApproveTopupRequestCommand(absent, null), stopped.Token).AsTask()),
            await Assert.ThrowsAsync<UnauthorizedException>(
                () => reject.Handle(new RejectTopupRequestCommand(absent, null), stopped.Token).AsTask())
        })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
            Assert.Equal("Tenant context is required.", error.Message);
            Assert.Equal("Error.TenantContextRequired", error.MessageKey);
            Assert.Null(error.ResourceSource);
            Assert.Empty(error.MessageArgs);
            Assert.Empty(error.ErrorMessages);
        }

        await AssertNoWritesAsync(initial);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancelled_work_and_absent_requests_leave_the_ledger_alone(bool approve)
    {
        var request = await SeedAsync();
        var initial = await ChangesAsync();
        await using var db = Open();
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(Token);
        await stopped.CancelAsync();
        var cancellation = await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => DecideAsync(db, approve, Owner, request.Id, null, stopped.Token));
        Assert.Equal(stopped.Token, cancellation.CancellationToken);
        foreach (var id in new[] { Guid.Empty, Guid.NewGuid() })
        {
            var missing = await Assert.ThrowsAsync<NotFoundException>(
                () => DecideAsync(db, approve, Owner, id, null, Token));
            Localized(missing, HttpStatusCode.NotFound, "Billing.TopupRequestNotFound",
                $"Top-up request {id} not found.", id);
        }

        await AssertNoWritesAsync(initial);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Cancellation_at_save_propagates_without_a_committed_decision(bool approve)
    {
        var request = await SeedAsync();
        using var source = CancellationTokenSource.CreateLinkedTokenSource(Token);
        _observed.BeforeWrite = source.Cancel;
        await using (var db = Open())
        {
            var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => DecideAsync(db, approve, Owner, request.Id, "operator", source.Token));
            Assert.Equal(source.Token, failure.CancellationToken);
        }

        Assert.Equal(source.Token, Assert.Single(_observed.Saves));
        Assert.Empty(_observed.Events);
        await AssertPendingAsync(request);
    }

    [Theory]
    [InlineData(TopupRequestStatus.Pending, "tenant-south")]
    [InlineData(TopupRequestStatus.Invoiced, "TENANT-NORTH")]
    [InlineData(TopupRequestStatus.Completed, "ROOT")]
    [InlineData(TopupRequestStatus.Rejected, "tenant-south")]
    [InlineData(TopupRequestStatus.Cancelled, "tenant-north ")]
    public async Task Ownership_precedes_status_and_only_authorized_callers_see_state_errors(
        TopupRequestStatus status, string other)
    {
        var request = await SeedAsync(status);
        var initial = await ChangesAsync();
        await using var db = Open();
        var approval = await Assert.ThrowsAsync<UnauthorizedException>(
            () => DecideAsync(db, true, other, request.Id, null, Token));
        Localized(approval, HttpStatusCode.Unauthorized, "Billing.CannotApproveTopupForOtherTenant",
            "You can only approve top-up requests for your own tenant.");
        var rejection = await Assert.ThrowsAsync<UnauthorizedException>(
            () => DecideAsync(db, false, other, request.Id, null, Token));
        Localized(rejection, HttpStatusCode.Unauthorized, "Billing.CannotRejectTopupForOtherTenant",
            "You can only reject top-up requests for your own tenant.");

        if (status != TopupRequestStatus.Pending)
        {
            await AssertTerminalAsync(db, Owner, request.Id, status);
            await AssertTerminalAsync(db, Root, request.Id, status);
        }

        await AssertNoWritesAsync(initial);
        await using var read = Open();
        Assert.Equivalent(request, await read.TopupRequests.SingleAsync(Token), strict: true);
    }

    [Fact]
    public async Task Wallet_currency_conflict_applies_only_to_an_authorized_approval()
    {
        var request = await SeedAsync(walletCurrency: "USD");
        var initial = await ChangesAsync();
        await using var db = Open();
        var denied = await Assert.ThrowsAsync<UnauthorizedException>(
            () => DecideAsync(db, true, "other", request.Id, null, Token));
        Localized(denied, HttpStatusCode.Unauthorized, "Billing.CannotApproveTopupForOtherTenant",
            "You can only approve top-up requests for your own tenant.");
        var conflict = await Assert.ThrowsAsync<CustomException>(
            () => DecideAsync(db, true, Root, request.Id, null, Token));
        Localized(conflict, HttpStatusCode.Conflict, "Billing.TopupCurrencyMismatch",
            "The wallet currencies conflict.", "OMR", "USD");
        await AssertNoWritesAsync(initial);
        Assert.Equal(request.Id, await DecideAsync(db, false, Owner, request.Id, null, Token));
        await AssertWalletAsync("USD");
    }

    [Theory]
    [InlineData(Owner, "  إثبات غير مكتمل  ", "OMR")]
    [InlineData(Root, null, null)]
    public async Task Rejection_preserves_the_reason_and_cannot_be_overwritten_by_a_stale_decision(
        string caller, string? reason, string? currency)
    {
        var request = await SeedAsync(walletCurrency: currency);
        var initial = await ChangesAsync();
        await using var stale = Open();
        await stale.TopupRequests.AsTracking().SingleAsync(Token);
        await using (var db = Open())
        {
            Assert.Equal(request.Id, await DecideAsync(db, false, caller, request.Id, reason, Token));
        }

        await AssertTerminalAsync(stale, Owner, request.Id, TopupRequestStatus.Rejected);
        Assert.Equal(Token, Assert.Single(_observed.Saves));
        Assert.Empty(_observed.Events);
        Assert.Equal(initial + 1, await ChangesAsync());
        await using var read = Open();
        var saved = await AssertDecisionAsync(read, request, TopupRequestStatus.Rejected);
        Assert.Equal(reason, saved.DecisionNote);
        Assert.Null(saved.InvoiceId);
        Assert.False(await read.Invoices.AnyAsync(Token));
        Assert.False(await read.InvoiceLineItems.AnyAsync(Token));
        await AssertWalletAsync(currency);
    }

    [Theory]
    [InlineData(Owner, "OMR")]
    [InlineData(Root, null)]
    public async Task Approval_issues_once_for_the_owner_and_only_payment_credits_the_wallet(
        string caller, string? currency)
    {
        var request = await SeedAsync(walletCurrency: currency);
        var initial = await ChangesAsync();
        await using var stale = Open();
        await stale.TopupRequests.AsTracking().SingleAsync(Token);
        Guid invoiceId;
        await using (var db = Open())
        {
            invoiceId = await DecideAsync(db, true, caller, request.Id, "operator comment", Token);
        }

        Assert.NotEqual(Guid.Empty, invoiceId);
        Assert.NotEqual(request.Id, invoiceId);
        await AssertTerminalAsync(stale, Root, request.Id, TopupRequestStatus.Invoiced);
        Assert.Equal(Token, Assert.Single(_observed.Saves));
        Assert.Equal(initial + 3, await ChangesAsync());
        await using var read = Open();
        var saved = await AssertDecisionAsync(read, request, TopupRequestStatus.Invoiced);
        Assert.Equal(request.Note, saved.DecisionNote);
        Assert.Equal(invoiceId, saved.InvoiceId);
        var invoice = await read.Invoices.SingleAsync(Token);
        Assert.Equal(invoiceId, invoice.Id);
        Assert.Equal(Owner, invoice.TenantId);
        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
        Assert.Equal(InvoicePurpose.Topup, invoice.Purpose);
        Assert.Equal(request.Amount, invoice.SubtotalAmount);
        var line = await read.InvoiceLineItems.SingleAsync(Token);
        Assert.Equal(invoiceId, line.InvoiceId);
        Assert.Equal(InvoiceLineItemKind.Adjustment, line.Kind);
        Assert.Equal(request.Amount, line.Amount);
        var delivery = Assert.Single(_observed.Events);
        Assert.Equal(Token, delivery.Token);
        var issued = Assert.IsType<InvoiceIssuedIntegrationEvent>(delivery.Event);
        Assert.Equal(Owner, issued.TenantId);
        Assert.Equal(invoiceId, issued.InvoiceId);
        Assert.Equal(invoice.InvoiceNumber, issued.InvoiceNumber);
        Assert.Equal(Amount, issued.Amount);
        Assert.Equal("OMR", issued.Currency);
        await AssertWalletAsync(currency);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await using var payment = Open(observe: false);
            await Billing(payment, Context(Owner)).MarkInvoicePaidAsync(invoiceId, Token);
        }

        await AssertTerminalAsync(stale, Owner, request.Id, TopupRequestStatus.Completed);
        Assert.Single(_observed.Saves);
        Assert.Single(_observed.Events);
        Assert.Equal(InvoiceStatus.Paid, (await read.Invoices.SingleAsync(Token)).Status);
        var completed = await read.TopupRequests.SingleAsync(Token);
        Assert.Equal(TopupRequestStatus.Completed, completed.Status);
        Assert.NotNull(completed.CompletedAtUtc);
        Assert.Equal(saved.DecidedAtUtc, completed.DecidedAtUtc);
        var wallet = await read.Wallets.SingleAsync(Token);
        Assert.Equal(Owner, wallet.TenantId);
        Assert.Equal(new Money(Amount + (currency is null ? 0m : 5m), "OMR"), wallet.Balance);
        var credit = await read.WalletTransactions.SingleAsync(t => t.Kind == WalletTransactionKind.Topup, Token);
        Assert.Equal(Owner, credit.TenantId);
        Assert.Equal(wallet.Id, credit.WalletId);
        Assert.Equal(request.Id.ToString(), credit.ReferenceId);
        Assert.Equal(request.Amount, credit.Amount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_callers_transaction_can_roll_back_either_decision(bool approve)
    {
        var request = await SeedAsync();
        await using (var db = Open())
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Token);
            await DecideAsync(db, approve, Owner, request.Id, "decision", Token);
            Assert.Same(transaction, db.Database.CurrentTransaction);
            var observed = await db.TopupRequests.SingleAsync(Token);
            Assert.Equal(approve ? TopupRequestStatus.Invoiced : TopupRequestStatus.Rejected, observed.Status);
            await transaction.RollbackAsync(Token);
        }

        Assert.Equal(Token, Assert.Single(_observed.Saves));
        await AssertPendingAsync(request);
    }

    [Fact]
    public async Task A_failed_outbox_write_rolls_back_issuance_and_allows_a_clean_retry()
    {
        var request = await SeedAsync();
        var failure = new InvalidOperationException("outbox unavailable");
        _observed.Failure = failure;
        await using (var db = Open())
        {
            var actual = await Assert.ThrowsAsync<InvalidOperationException>(
                () => DecideAsync(db, true, Root, request.Id, null, Token));
            Assert.Same(failure, actual);
        }

        Assert.Equal(Token, Assert.Single(_observed.Saves));
        Assert.Equal(Token, Assert.Single(_observed.Events).Token);
        await AssertPendingAsync(request);
        _observed.Failure = null;
        await using var retry = Open();
        var invoiceId = await DecideAsync(retry, true, Root, request.Id, null, Token);
        await using var read = Open();
        Assert.Equal(invoiceId, (await read.Invoices.SingleAsync(Token)).Id);
        Assert.Equal(invoiceId, (await read.TopupRequests.SingleAsync(Token)).InvoiceId);
        Assert.Equal(2, _observed.Events.Count);
    }

    private async Task AssertTerminalAsync(BillingDbContext db, string caller, Guid id, TopupRequestStatus status)
    {
        var rejection = await Assert.ThrowsAsync<CustomException>(
            () => DecideAsync(db, false, caller, id, "replacement", Token));
        Localized(rejection, HttpStatusCode.Conflict, "Billing.TopupRequestCannotBeRejected",
            $"Top-up request {id} cannot be rejected because it is {status} (only Pending requests can be rejected).",
            id, status);
        var approval = await Assert.ThrowsAsync<NotFoundException>(
            () => DecideAsync(db, true, caller, id, null, Token));
        Localized(approval, HttpStatusCode.NotFound, "Billing.TopupRequestNotFoundOrNotPending",
            "No pending top-up request was found.", id);
    }

    private static void Localized(CustomException error, HttpStatusCode status, string key, string fallback,
        params object[] arguments)
    {
        Assert.Equal(status, error.StatusCode);
        Assert.Equal(key, error.MessageKey);
        Assert.Equal(fallback, error.Message);
        Assert.Equal(typeof(BillingResources), error.ResourceSource);
        Assert.Equal<object>(arguments, error.MessageArgs);
        Assert.Empty(error.ErrorMessages);
    }

    private async Task AssertNoWritesAsync(long baseline)
    {
        Assert.Empty(_observed.Saves);
        Assert.Empty(_observed.Events);
        Assert.Equal(baseline, await ChangesAsync());
    }

    private async Task AssertPendingAsync(TopupRequest request)
    {
        await using var read = Open();
        Assert.Equivalent(request, await read.TopupRequests.SingleAsync(Token), strict: true);
        Assert.False(await read.Invoices.AnyAsync(Token));
        Assert.False(await read.InvoiceLineItems.AnyAsync(Token));
        await AssertWalletAsync("OMR");
    }

    private static async Task<TopupRequest> AssertDecisionAsync(
        BillingDbContext db, TopupRequest request, TopupRequestStatus expected)
    {
        var saved = await db.TopupRequests.SingleAsync(Token);
        Assert.Equal(request.Id, saved.Id);
        Assert.Equal(request.TenantId, saved.TenantId);
        Assert.Equal(request.Amount, saved.Amount);
        Assert.Equal(request.Note, saved.Note);
        Assert.Equal(request.RequestedBy, saved.RequestedBy);
        Assert.Equal(request.CreatedAtUtc, saved.CreatedAtUtc);
        Assert.Equal(expected, saved.Status);
        Assert.NotNull(saved.DecidedAtUtc);
        Assert.Null(saved.CompletedAtUtc);
        return saved;
    }

    private async Task AssertWalletAsync(string? currency)
    {
        await using var read = Open();
        if (currency is null)
        {
            Assert.False(await read.Wallets.AnyAsync(Token));
            Assert.False(await read.WalletTransactions.AnyAsync(Token));
            return;
        }

        var wallet = await read.Wallets.SingleAsync(Token);
        Assert.Equal(Owner, wallet.TenantId);
        Assert.Equal(new Money(5m, currency), wallet.Balance);
        var opening = await read.WalletTransactions.SingleAsync(Token);
        Assert.Equal(wallet.Id, opening.WalletId);
        Assert.Equal(WalletTransactionKind.Adjustment, opening.Kind);
        Assert.Equal(wallet.Balance, opening.Amount);
    }

    private async Task<long> ChangesAsync()
    {
        // SQLite counts affected rows across all contexts using this connection, including direct SQL.
        await using var command = _connection.CreateCommand();
        command.CommandText = "SELECT total_changes()";
        return Assert.IsType<long>(await command.ExecuteScalarAsync(Token));
    }

    private BillingDbContext Open(bool observe = true)
    {
        var options = new DbContextOptionsBuilder<BillingDbContext>().UseSqlite(_connection)
            .ReplaceService<IModelCustomizer, BillingSqliteDefaults>()
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        if (observe)
        {
            options.AddInterceptors(_observed);
        }

        return new BillingDbContext(options.Options);
    }

    private async Task<TopupRequest> SeedAsync(
        TopupRequestStatus status = TopupRequestStatus.Pending, string? walletCurrency = "OMR")
    {
        await using var db = Open(observe: false);
        var request = TopupRequest.Create(Owner, Amount, "OMR", RequestNote, "requester");
        db.TopupRequests.Add(request);
        switch (status)
        {
            case TopupRequestStatus.Pending:
                break;
            case TopupRequestStatus.Rejected:
                request.Reject("earlier refusal");
                break;
            case TopupRequestStatus.Invoiced:
            case TopupRequestStatus.Completed:
                request.MarkInvoiced(Guid.NewGuid(), "earlier approval");
                if (status == TopupRequestStatus.Completed)
                {
                    request.MarkCompleted();
                }

                break;
            case TopupRequestStatus.Cancelled:
                // Cancelled is a supported stored state without a public transition on the aggregate.
                db.Entry(request).Property(r => r.Status).CurrentValue = status;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(status));
        }

        if (walletCurrency is not null)
        {
            var wallet = Wallet.Create(Owner, walletCurrency);
            wallet.Credit(new Money(5m, walletCurrency), WalletTransactionKind.Adjustment, "opening balance", null);
            db.Wallets.Add(wallet);
        }

        await db.SaveChangesAsync(Token);
        return request;
    }

    private Task<Guid> DecideAsync(
        BillingDbContext db, bool approve, string? caller, Guid id, string? text, CancellationToken token)
    {
        var tenant = Context(caller);
        if (approve)
        {
            var handler = new ApproveTopupRequestCommandHandler(
                db: db, billing: Billing(db, tenant), tenantAccessor: tenant);
            return handler.Handle(command: new ApproveTopupRequestCommand(id, text), cancellationToken: token).AsTask();
        }

        var reject = new RejectTopupRequestCommandHandler(db: db, tenantAccessor: tenant);
        return reject.Handle(command: new RejectTopupRequestCommand(id, text), cancellationToken: token).AsTask();
    }

    private static IMultiTenantContextAccessor<AppTenantInfo> Context(string? caller)
    {
        var tenant = caller is null ? null : new AppTenantInfo(caller, caller) { IsActive = true };
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(tenant));
        return accessor;
    }

    private BillingService Billing(BillingDbContext db, IMultiTenantContextAccessor<AppTenantInfo> tenant)
        => new(db, Substitute.For<IUsageReporter>(), Substitute.For<IMultiTenantStore<AppTenantInfo>>(),
            tenant, _observed, TimeProvider.System, NullLogger<BillingService>.Instance);

    private sealed class Observations : SaveChangesInterceptor, IOutboxWriter
    {
        public List<CancellationToken> Saves { get; } = [];
        public List<(IIntegrationEvent Event, CancellationToken Token)> Events { get; } = [];
        public Exception? Failure { get; set; }
        public Action? BeforeWrite { get; set; }

        public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
            => throw new InvalidOperationException("Decisions require asynchronous persistence.");

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Saves.Add(cancellationToken);
            BeforeWrite?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(result);
        }

        public Task AddAsync(IIntegrationEvent @event, CancellationToken ct = default)
        {
            Events.Add((@event, ct));
            return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
        }
    }
}

// Keep the deployed mapping intact. Only the unrelated plan's empty JSON
// default needs different SQL when EF creates this isolated SQLite database.
public sealed class BillingSqliteDefaults(ModelCustomizerDependencies services) : RelationalModelCustomizer(services)
{
    public override void Customize(ModelBuilder modelBuilder, DbContext context)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ArgumentNullException.ThrowIfNull(context);
        base.Customize(modelBuilder, context);
        var defaults = modelBuilder.Model.GetEntityTypes()
            .SelectMany(type => type.GetDeclaredProperties())
            .Where(property => property.GetDefaultValueSql()?.Contains("::jsonb", StringComparison.Ordinal) == true);
        var rates = Assert.Single(defaults);
        Assert.Equal("_overageRates", rates.Name);
        Assert.Equal("'{}'::jsonb", rates.GetDefaultValueSql());
        rates.SetDefaultValueSql("'{}'");
    }
}
