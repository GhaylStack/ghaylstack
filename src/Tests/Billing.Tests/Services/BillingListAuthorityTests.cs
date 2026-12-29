using Finbuckle.MultiTenant.Abstractions;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Multitenancy;
using GhaylStack.Framework.Shared.Quota;
using GhaylStack.Modules.Billing.Contracts.v1.Invoices;
using GhaylStack.Modules.Billing.Contracts.v1.Usage;
using GhaylStack.Modules.Billing.Contracts.v1.Wallets;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Domain;
using GhaylStack.Modules.Billing.Features.v1.Invoices.GetInvoices;
using GhaylStack.Modules.Billing.Features.v1.Usage.GetUsageSnapshots;
using GhaylStack.Modules.Billing.Features.v1.Wallets.GetTopupRequests;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace Billing.Tests.Services;

public sealed class BillingListAuthorityTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("invoices", null)]
    [InlineData("invoices", "")]
    [InlineData("invoices", " \t ")]
    [InlineData("usage", null)]
    [InlineData("usage", "")]
    [InlineData("usage", "\u2003")]
    [InlineData("topups", null)]
    [InlineData("topups", "")]
    [InlineData("topups", "  ")]
    public async Task ACallerWithoutAnIdentifierCannotReadTheSharedLedger(string view, string? caller)
    {
        await using var db = await SeedAsync();
        await Should.ThrowAsync<UnauthorizedException>(() => ReadAsync(db, view, caller, "tenant-a"));
    }

    [Theory]
    [InlineData("invoices")]
    [InlineData("usage")]
    [InlineData("topups")]
    public async Task TenantSelectionIsForcedExceptForTheExactRootOperator(string view)
    {
        await using var db = await SeedAsync();
        (await ReadAsync(db, view, "tenant-b", "tenant-a")).ShouldBe(new[] { "tenant-b" });
        (await ReadAsync(db, view, "tenant-a", null)).ShouldBe(new[] { "tenant-a" });
        (await ReadAsync(db, view, "ROOT", null)).ShouldBeEmpty();
        var root = MultitenancyConstants.Root.Id;
        (await ReadAsync(db, view, root, "tenant-b")).ShouldBe(new[] { "tenant-b" });
        (await ReadAsync(db, view, root, null)).ShouldBe(new[] { "tenant-a", "tenant-b" });
    }

    private static async Task<string[]> ReadAsync(BillingDbContext db, string view, string? caller, string? filter)
    {
        var tenant = caller is null ? null : new AppTenantInfo(caller, caller) { IsActive = true };
        var accessor = Substitute.For<IMultiTenantContextAccessor<AppTenantInfo>>();
        accessor.MultiTenantContext.Returns(new MultiTenantContext<AppTenantInfo>(tenant));

        IEnumerable<string> identifiers = view switch
        {
            "invoices" => (await new GetInvoicesQueryHandler(db, accessor).Handle(
                new GetInvoicesQuery(TenantId: filter), Token)).Items.Select(row => row.TenantId),
            "usage" => (await new GetUsageSnapshotsQueryHandler(db, accessor).Handle(
                new GetUsageSnapshotsQuery(TenantId: filter), Token)).Select(row => row.TenantId),
            "topups" => (await new GetTopupRequestsQueryHandler(db, accessor).Handle(
                new GetTopupRequestsQuery(TenantId: filter), Token)).Items.Select(row => row.TenantId),
            _ => throw new ArgumentOutOfRangeException(nameof(view))
        };
        return identifiers.Order(StringComparer.Ordinal).ToArray();
    }

    private static async Task<BillingDbContext> SeedAsync()
    {
        var options = new DbContextOptionsBuilder<BillingDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N")).Options;
        await using var writer = new BillingDbContext(options);
        foreach (var owner in new[] { "tenant-a", "tenant-b" })
        {
            writer.Invoices.Add(Invoice.CreateDraft(owner, "inv-" + owner, 2026, 10, "USD"));
            writer.TopupRequests.Add(TopupRequest.Create(owner, 40m, "USD", null, null));
            writer.UsageSnapshots.Add(UsageSnapshot.Capture(owner, 2026, 10, QuotaResource.ApiCalls, 2, 10));
        }
        await writer.SaveChangesAsync(Token);
        return new BillingDbContext(options);
    }
}
