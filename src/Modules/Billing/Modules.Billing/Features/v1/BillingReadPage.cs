using GhaylStack.Framework.Persistence;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Billing.Contracts;
using GhaylStack.Modules.Billing.Contracts.Dtos;
using GhaylStack.Modules.Billing.Data;
using GhaylStack.Modules.Billing.Features.v1.Invoices;
using GhaylStack.Modules.Billing.Mappings;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Billing.Features.v1;

internal static class BillingReadPage
{
    internal static ValueTask<PagedResponse<InvoiceDto>> InvoicesAsync(
        BillingDbContext db, string? tenant, InvoiceStatus? status, int? year, int? month,
        int page, int size, CancellationToken cancellationToken)
    {
        var invoices = db.Invoices.AsNoTracking();
        if (tenant is not null)
        {
            invoices = invoices.Where(row => row.TenantId == tenant);
        }

        if (status is { } state)
        {
            invoices = invoices.Where(row => row.Status == state);
        }

        if (year is { } periodYear)
        {
            invoices = invoices.Where(row => row.PeriodYear == periodYear);
        }

        if (month is { } periodMonth)
        {
            invoices = invoices.Where(row => row.PeriodMonth == periodMonth);
        }

        return ReadAsync(invoices.Include(row => row.LineItems).OrderByDescending(row => row.CreatedAtUtc),
            page, size, row => row.ToDto(), cancellationToken);
    }

    internal static ValueTask<PagedResponse<TopupRequestDto>> TopupsAsync(
        BillingDbContext db, string? tenant, TopupRequestStatus? status,
        int page, int size, CancellationToken cancellationToken)
    {
        var requests = db.TopupRequests.AsNoTracking();
        if (tenant is not null)
        {
            requests = requests.Where(row => row.TenantId == tenant);
        }

        if (status is { } state)
        {
            requests = requests.Where(row => row.Status == state);
        }

        return ReadAsync(requests.OrderByDescending(row => row.CreatedAtUtc),
            page, size, row => row.ToDto(), cancellationToken);
    }

    private static async ValueTask<PagedResponse<TDto>> ReadAsync<TEntity, TDto>(
        IOrderedQueryable<TEntity> rows, int page, int size, Func<TEntity, TDto> map,
        CancellationToken cancellationToken)
    {
        var offset = PaginationExtensions.GetOffset(page, size);
        var count = await rows.LongCountAsync(cancellationToken);
        var results = await rows.Skip(offset).Take(size).ToListAsync(cancellationToken);
        return new PagedResponse<TDto>
        {
            PageNumber = page,
            PageSize = size,
            TotalCount = count,
            TotalPages = (int)Math.Ceiling((decimal)count / size),
            Items = results.ConvertAll(row => map(row))
        };
    }
}
