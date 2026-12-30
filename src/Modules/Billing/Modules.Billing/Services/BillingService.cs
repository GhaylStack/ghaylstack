using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Domain;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Eventing.Abstractions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Contracts.Events;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using GhaylStack.Modules.Billing.Localization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Billing.Services;

public sealed class BillingService(
    BillingDbContext db,
    IUsageReporter usageReporter,
    IMultiTenantStore<AppTenantInfo> tenantStore,
    IMultiTenantContextAccessor<AppTenantInfo> tenantAccessor,
    IOutboxWriter outbox,
    TimeProvider timeProvider,
    ILogger<BillingService> logger) : IBillingService
{
    private const string TopupLabel = "WhatsApp wallet top-up";
    private static readonly Action<ILogger, string, int, int, Exception?> LogSkippedTenant =
        LoggerMessage.Define<string, int, int>(LogLevel.Error, new EventId(1, "UsageInvoiceFailed"),
            "Usage invoice generation failed for tenant {TenantId} in {Year}-{Month}.");

    public Task<Invoice?> GenerateInvoiceForPeriodAsync(
        string tenantId, int periodYear, int periodMonth, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return BillingWrite.RunAsync<Invoice?>(db, async ct =>
        {
            var prior = await UsageInvoices(periodYear, periodMonth)
                .Include(i => i.LineItems)
                .SingleOrDefaultAsync(i => i.TenantId == tenantId, ct).ConfigureAwait(false);
            if (prior is not null)
            {
                BillingAccess.EnsureOwner(tenantId, prior.TenantId);
                return prior;
            }

            var subscription = await ActiveSubscriptions()
                .SingleOrDefaultAsync(s => s.TenantId == tenantId, ct).ConfigureAwait(false);
            if (subscription is null)
            {
                return null;
            }

            BillingAccess.EnsureOwner(tenantId, subscription.TenantId);
            var plan = await PlanAsync(tenantId, subscription.PlanId, ct).ConfigureAwait(false);
            var number = DocumentNumber("USG", tenantId, periodYear, periodMonth);
            var draft = Invoice.CreateDraft(tenantId, number, periodYear, periodMonth, plan.Currency);
            var usage = await usageReporter.CaptureForPeriodAsync(tenantId, periodYear, periodMonth, ct)
                .ConfigureAwait(false);
            foreach (var sample in usage)
            {
                ct.ThrowIfCancellationRequested();
                BillingAccess.EnsureOwner(tenantId, sample.TenantId);
                if (sample.PeriodYear != periodYear || sample.PeriodMonth != periodMonth)
                {
                    throw new InvalidOperationException("Usage is outside the requested billing period.");
                }

                AddOverage(draft, plan, sample);
            }

            db.Invoices.Add(draft);
            await db.SaveChangesAsync(false, ct).ConfigureAwait(false);
            return draft;
        }, cancellationToken);
    }

    public async Task<int> GenerateInvoicesForAllTenantsAsync(
        int periodYear, int periodMonth, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenants = await tenantStore.GetAllAsync().WaitAsync(cancellationToken).ConfigureAwait(false);
        var candidates = tenants.Where(t => t.IsActive).Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        candidates.IntersectWith(await ActiveSubscriptions().Select(s => s.TenantId)
            .ToListAsync(cancellationToken).ConfigureAwait(false));
        candidates.ExceptWith(await UsageInvoices(periodYear, periodMonth).Select(i => i.TenantId)
            .ToListAsync(cancellationToken).ConfigureAwait(false));

        var retained = db.ChangeTracker.Entries().Select(e => e.Entity).ToHashSet(ReferenceEqualityComparer.Instance);
        var generated = 0;
        foreach (var tenantId in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var invoice = await GenerateInvoiceForPeriodAsync(tenantId, periodYear, periodMonth, cancellationToken)
                    .ConfigureAwait(false);
                if (invoice is not null)
                {
                    generated++;
                }
            }
            catch (Exception error) when (error is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                LogSkippedTenant(logger, tenantId, periodYear, periodMonth, error);
            }
            finally
            {
                // The usage reporter shares this context and can persist snapshots before returning.
                foreach (var entry in db.ChangeTracker.Entries().Where(e => !retained.Contains(e.Entity)).ToArray())
                {
                    entry.State = EntityState.Detached;
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return generated;
    }

    public Task<Invoice?> CreateSubscriptionInvoiceAsync(
        string tenantId, Guid planId, DateTime periodStartUtc, DateTime periodEndUtc,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return BillingWrite.RunAsync<Invoice?>(db, async ct =>
        {
            var plan = await PlanAsync(tenantId, planId, ct).ConfigureAwait(false);
            var price = plan.TermPrice;
            if (price.Amount <= 0m)
            {
                return null;
            }

            var start = DateTime.SpecifyKind(periodStartUtc, DateTimeKind.Utc);
            var end = DateTime.SpecifyKind(periodEndUtc, DateTimeKind.Utc);
            var number = DocumentNumber("SUB", tenantId, start.Year, start.Month);
            // The existing business key permits one subscription invoice per tenant and start month.
            var prior = await db.Invoices.AsNoTracking().Include(i => i.LineItems)
                .SingleOrDefaultAsync(i => i.TenantId == tenantId && i.InvoiceNumber == number, ct)
                .ConfigureAwait(false);
            if (prior is not null)
            {
                BillingAccess.EnsureOwner(tenantId, prior.TenantId);
                return prior;
            }

            var invoice = Invoice.CreateDraft(tenantId, number, start.Year, start.Month, plan.Currency,
                InvoicePurpose.Subscription, start, end);
            var description = string.Create(CultureInfo.InvariantCulture,
                $"{plan.Name} — {plan.Interval} subscription ({start:yyyy-MM-dd} to {end:yyyy-MM-dd})");
            invoice.AddLineItem(InvoiceLineItemKind.BaseFee, description, 1m, price.Amount);
            return await IssueNewAsync(invoice, ct).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task<Wallet> GetOrCreateWalletAsync(
        string tenantId, string currency, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return BillingWrite.RunAsync(db, async ct =>
        {
            var wallet = await WalletAsync(tenantId, currency, true, ct).ConfigureAwait(false);
            if (db.Entry(wallet).State == EntityState.Added)
            {
                await db.SaveChangesAsync(false, ct).ConfigureAwait(false);
            }

            return wallet;
        }, cancellationToken);
    }

    public Task<Invoice> CreateTopupInvoiceAsync(
        string tenantId, Guid topupRequestId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return BillingWrite.RunAsync(db, async ct =>
        {
            var pending = db.TopupRequests.AsTracking().Where(r =>
                r.TenantId == tenantId && r.Id == topupRequestId && r.Status == TopupRequestStatus.Pending);
            if (BillingWrite.NeedsRowLock(db))
            {
                await pending.ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, r => r.Status), ct)
                    .ConfigureAwait(false);
            }

            var request = await pending.SingleOrDefaultAsync(ct).ConfigureAwait(false);
            if (request is not null && request.Status != TopupRequestStatus.Pending)
            {
                await db.Entry(request).ReloadAsync(ct).ConfigureAwait(false);
            }

            if (request is not { Status: TopupRequestStatus.Pending } || request.TenantId != tenantId)
            {
                throw new NotFoundException("No pending top-up request was found.").Localized<BillingResources>(
                    "Billing.TopupRequestNotFoundOrNotPending", topupRequestId);
            }

            var amount = request.Amount;
            var wallet = await db.Wallets.AsNoTracking().SingleOrDefaultAsync(w => w.TenantId == tenantId, ct)
                .ConfigureAwait(false);
            if (wallet is not null)
            {
                BillingAccess.EnsureOwner(tenantId, wallet.TenantId);
                if (!string.Equals(amount.Currency, wallet.Currency, StringComparison.Ordinal))
                {
                    throw CurrencyConflict().Localized<BillingResources>(
                        "Billing.TopupCurrencyMismatch", amount.Currency, wallet.Currency);
                }
            }

            var now = timeProvider.GetUtcNow().UtcDateTime;
            var number = DocumentNumber("TOP", tenantId, now.Year, now.Month) + "-" +
                topupRequestId.ToString("N")[^8..].ToUpperInvariant();
            var invoice = Invoice.CreateTopupDraft(tenantId, number, now.Year, now.Month,
                amount.Currency, amount.Amount, TopupDescription(amount));
            request.MarkInvoiced(invoice.Id, request.Note);
            return await IssueNewAsync(invoice, ct).ConfigureAwait(false);
        }, cancellationToken);
    }

    public Task IssueInvoiceAsync(Guid invoiceId, DateTime? dueAtUtc, CancellationToken cancellationToken = default) =>
        ChangeInvoiceAsync(invoiceId, (invoice, _) =>
        {
            invoice.Issue(dueAtUtc);
            return Task.CompletedTask;
        }, cancellationToken);

    public Task MarkInvoicePaidAsync(Guid invoiceId, CancellationToken cancellationToken = default) =>
        ChangeInvoiceAsync(invoiceId, async (invoice, ct) =>
        {
            if (invoice.Purpose == InvoicePurpose.Topup && invoice.Status == InvoiceStatus.Issued)
            {
                await PostCreditAsync(invoice, ct).ConfigureAwait(false);
            }

            invoice.MarkPaid();
        }, cancellationToken);

    public Task VoidInvoiceAsync(Guid invoiceId, string? reason, CancellationToken cancellationToken = default) =>
        ChangeInvoiceAsync(invoiceId, (invoice, _) =>
        {
            invoice.Void(reason);
            return Task.CompletedTask;
        }, cancellationToken);

    private Task<Guid> ChangeInvoiceAsync(
        Guid invoiceId, Func<Invoice, CancellationToken, Task> change, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tenantId = BillingAccess.RequireTenant(tenantAccessor);
        return BillingWrite.RunAsync(db, async ct =>
        {
            var tracked = db.Invoices.Local.FindEntry(invoiceId);
            var invoice = await BillingAccess.FindInvoiceAsync(db.Invoices.AsTracking(), tenantId, invoiceId, ct)
                .ConfigureAwait(false);
            var lockRow = BillingWrite.NeedsRowLock(db);
            if (lockRow)
            {
                await db.Invoices.Where(i => i.Id == invoice.Id && i.TenantId == invoice.TenantId)
                    .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, i => i.Status), ct).ConfigureAwait(false);
            }

            if (lockRow || tracked is not null)
            {
                var owner = invoice.TenantId;
                await db.Entry(invoice).ReloadAsync(ct).ConfigureAwait(false);
                if (db.Entry(invoice).State == EntityState.Detached || invoice.TenantId != owner)
                {
                    throw BillingAccess.MissingInvoice(invoiceId);
                }
            }

            await change(invoice, ct).ConfigureAwait(false);
            await db.SaveChangesAsync(false, ct).ConfigureAwait(false);
            return invoice.Id;
        }, cancellationToken);
    }

    private async Task PostCreditAsync(Invoice invoice, CancellationToken cancellationToken)
    {
        // InvoiceId is indexed but not unique. An ambiguous relationship cannot authorize a credit.
        var links = db.TopupRequests.AsTracking().Where(r => r.TenantId == invoice.TenantId &&
            r.InvoiceId == invoice.Id && r.Status == TopupRequestStatus.Invoiced &&
            !db.TopupRequests.Any(other => other.InvoiceId == invoice.Id && other.Id != r.Id));
        if (BillingWrite.NeedsRowLock(db))
        {
            await links.ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, r => r.Status), cancellationToken)
                .ConfigureAwait(false);
        }

        var request = await links.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (request is not null && request.Status != TopupRequestStatus.Invoiced)
        {
            await db.Entry(request).ReloadAsync(cancellationToken).ConfigureAwait(false);
        }

        if (request is not { Status: TopupRequestStatus.Invoiced } || request.InvoiceId != invoice.Id ||
            request.TenantId != invoice.TenantId || request.Amount.Amount <= 0m ||
            request.Amount.Amount != invoice.SubtotalAmount.Amount || request.Amount.Currency != invoice.Currency)
        {
            throw BillingAccess.MissingInvoice(invoice.Id);
        }

        var wallet = await WalletAsync(invoice.TenantId, invoice.Currency, false, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(invoice.Currency, wallet.Currency, StringComparison.Ordinal))
        {
            throw CurrencyConflict().Localized<BillingResources>(
                "Billing.WalletCurrencyMismatch", invoice.Currency, wallet.Currency);
        }
        var posting = wallet.Credit(invoice.SubtotalAmount, WalletTransactionKind.Topup, TopupLabel, request.Id.ToString());
        db.WalletTransactions.Add(posting);
        request.MarkCompleted();
    }

    private async Task<Wallet> WalletAsync(
        string tenantId, string currency, bool loadHistory, CancellationToken cancellationToken)
    {
        var scoped = db.Wallets.AsTracking().Where(w => w.TenantId == tenantId);
        if (BillingWrite.NeedsRowLock(db))
        {
            await scoped.ExecuteUpdateAsync(s => s.SetProperty(w => w.Status, w => w.Status), cancellationToken)
                .ConfigureAwait(false);
        }

        // A tracking query can otherwise return a stale owned balance from a previous command.
        var cached = db.Wallets.Local.FirstOrDefault(w => w.TenantId == tenantId);
        if (cached is not null)
        {
            var current = await scoped.AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (current?.Id != cached.Id || current.Status != cached.Status || current.UpdatedAtUtc != cached.UpdatedAtUtc ||
                current.Balance.Amount != cached.Balance.Amount || current.Currency != cached.Currency)
            {
                db.Entry(cached).State = EntityState.Detached;
            }
        }

        if (loadHistory)
        {
            scoped = scoped.Include(w => w.Transactions.Where(t => t.TenantId == tenantId));
        }

        var wallet = await scoped.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (wallet is not null)
        {
            BillingAccess.EnsureOwner(tenantId, wallet.TenantId);
            return wallet;
        }

        var currencies = await db.TopupRequests.AsNoTracking()
            .Where(r => r.TenantId == tenantId &&
                (r.Status == TopupRequestStatus.Pending || r.Status == TopupRequestStatus.Invoiced))
            .Select(r => r.Amount.Currency).Distinct().Take(2).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (currencies.Count > 1)
        {
            throw CurrencyConflict().Localized<BillingResources>("Billing.WalletPendingCurrencyConflict");
        }

        var created = Wallet.Create(tenantId, currencies.FirstOrDefault() ?? currency);
        db.Wallets.Add(created);
        return created;
    }

    private async Task<Invoice> IssueNewAsync(Invoice invoice, CancellationToken cancellationToken)
    {
        invoice.Issue();
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync(false, cancellationToken).ConfigureAwait(false);

        var issued = new InvoiceIssuedIntegrationEvent(
            Guid.CreateVersion7(), timeProvider.GetUtcNow().UtcDateTime, invoice.TenantId,
            Guid.CreateVersion7().ToString("N"), "Billing", invoice.Id, invoice.InvoiceNumber,
            invoice.SubtotalAmount.Amount, invoice.Currency, invoice.DueAtUtc, invoice.PeriodYear, invoice.PeriodMonth);
        await outbox.AddAsync(issued, cancellationToken).ConfigureAwait(false);
        return invoice;
    }

    private IQueryable<Invoice> UsageInvoices(int year, int month) =>
        db.Invoices.AsNoTracking().Where(i => i.Purpose == InvoicePurpose.Usage &&
            i.PeriodYear == year && i.PeriodMonth == month);

    private IQueryable<Subscription> ActiveSubscriptions() =>
        db.Subscriptions.AsNoTracking().Where(s => s.Status == SubscriptionStatus.Active);

    private async Task<BillingPlan> PlanAsync(string tenantId, Guid planId, CancellationToken cancellationToken) =>
        await db.Plans.AsNoTracking().SingleOrDefaultAsync(p => p.Id == planId, cancellationToken).ConfigureAwait(false)
        ?? throw new NotFoundException("The tenant's billing plan was not found.")
            .Localized<BillingResources>("Billing.PlanNotFoundForTenant", planId, tenantId);

    private static void AddOverage(Invoice draft, BillingPlan plan, UsageSnapshot sample)
    {
        var units = sample.Overage;
        var rate = plan.GetOverageRate(sample.Resource);
        if (units > 0 && rate > 0m)
        {
            var label = string.Create(CultureInfo.InvariantCulture, $"{sample.Resource} overage ({units} units)");
            draft.AddLineItem(InvoiceLineItemKind.Overage, label, units, rate).AttachResource(sample.Resource);
        }
    }

    private static string DocumentNumber(string prefix, string tenantId, int year, int month)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(tenantId));
        var token = Convert.ToHexString(digest.AsSpan(0, 6));
        return string.Create(CultureInfo.InvariantCulture, $"{prefix}-{year:0000}{month:00}-{token}");
    }

    private static string TopupDescription(Money amount)
    {
        var digits = Money.FractionDigits(amount.Currency);
        if (decimal.Round(amount.Amount, digits) != amount.Amount)
        {
            throw new CustomException("The top-up exceeds the currency precision.", errors: null, HttpStatusCode.BadRequest)
                .Localized<BillingResources>("Billing.TopupAmountPrecision", amount.Currency, digits);
        }

        var formatted = amount.Amount.ToString(digits == 3 ? "F3" : "F2", CultureInfo.InvariantCulture);
        return $"{TopupLabel} ({formatted} {amount.Currency})";
    }

    private static CustomException CurrencyConflict() =>
        new("The wallet currencies conflict.", errors: null, HttpStatusCode.Conflict);
}
