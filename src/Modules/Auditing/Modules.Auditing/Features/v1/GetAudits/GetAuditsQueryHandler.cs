using System.Linq.Expressions;
using GhaylStack.Framework.Core.Context;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Contracts.Authorization;
using GhaylStack.Modules.Auditing.Contracts.Dtos;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAudits;
using GhaylStack.Modules.Auditing.Localization;
using GhaylStack.Modules.Auditing.Persistence;
using GhaylStack.Modules.Identity.Contracts.Services;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Auditing.Features.v1.GetAudits;

public sealed class GetAuditsQueryHandler(
    AuditDbContext dbContext,
    ICurrentUser currentUser,
    IUserPermissionService permissions,
    TimeProvider timeProvider) : IQueryHandler<GetAuditsQuery, PagedResponse<AuditSummaryDto>>
{
    public const int MaxWindowDays = 90;
    public static readonly TimeSpan MaxWindow = TimeSpan.FromDays(MaxWindowDays);
    public static readonly TimeSpan DefaultWindow = TimeSpan.FromDays(7);

    public async ValueTask<PagedResponse<AuditSummaryDto>> Handle(GetAuditsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var read = new AuditRead(dbContext, currentUser, permissions, timeProvider);
        var visible = await read.WindowAsync(query.TenantId, query.FromUtc, query.ToUtc,
            summary: false, cancellationToken).ConfigureAwait(false);
        var filtered = Filter(visible, query, dbContext.Database.IsNpgsql());
        var total = await filtered.LongCountAsync(cancellationToken).ConfigureAwait(false);
        var size = Math.Clamp(query.PageSize ?? 20, 1, 100);
        var pages = (int)Math.Min(int.MaxValue, Math.Ceiling((decimal)total / size));
        int requested = Math.Clamp(query.PageNumber ?? 1, 1, 1_000_000);
        int page = Math.Min(requested, Math.Max(1, pages));

        var result = await filtered.OrderByDescending(row => row.OccurredAtUtc)
            .Skip((page - 1) * size).Take(size).Select(AuditRead.Summary)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new PagedResponse<AuditSummaryDto>
        {
            Items = result,
            PageNumber = page,
            PageSize = size,
            TotalCount = total,
            TotalPages = pages
        };
    }

    private static IQueryable<AuditRecord> Filter(IQueryable<AuditRecord> rows, GetAuditsQuery query, bool postgres)
    {
        if (query.EventType is { } included)
        {
            rows = rows.Where(row => row.EventType == (int)included);
        }

        if (query.ExcludeEventType is { } excluded)
        {
            rows = rows.Where(row => row.EventType != (int)excluded);
        }

        if (query.Severity is { } severity)
        {
            rows = rows.Where(row => row.Severity == (byte)severity);
        }

        if (query.Tags is { } tags && tags != AuditTag.None)
        {
            rows = rows.Where(row => (row.Tags & (long)tags) != 0);
        }

        if (!string.IsNullOrWhiteSpace(query.UserId))
        {
            rows = rows.Where(row => row.UserId == query.UserId);
        }

        if (!string.IsNullOrWhiteSpace(query.TraceId))
        {
            rows = rows.Where(row => row.TraceId == query.TraceId);
        }

        if (!string.IsNullOrWhiteSpace(query.CorrelationId))
        {
            rows = rows.Where(row => row.CorrelationId == query.CorrelationId);
        }

        if (!string.IsNullOrWhiteSpace(query.Source))
        {
            rows = rows.Where(row => row.Source == query.Source);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            // The public search contract accepts SQL wildcard characters in its pattern.
            var pattern = $"%{query.Search}%";
            rows = postgres
                ? rows.Where(row => EF.Functions.ILike(AuditJsonbFunctions.AsText(row.PayloadJson), pattern)
                    || (row.Source != null && EF.Functions.ILike(row.Source, pattern))
                    || (row.UserName != null && EF.Functions.ILike(row.UserName, pattern)))
                : rows.Where(row => EF.Functions.Like(row.PayloadJson, pattern)
                    || (row.Source != null && EF.Functions.Like(row.Source, pattern))
                    || (row.UserName != null && EF.Functions.Like(row.UserName, pattern)));
        }

        return rows;
    }
}

internal sealed class AuditRead(
    AuditDbContext database, ICurrentUser actor, IUserPermissionService permissions, TimeProvider clock)
{
    internal static readonly Expression<Func<AuditRecord, AuditSummaryDto>> Summary =
        static entry => new AuditSummaryDto
        {
            Id = entry.Id,
            OccurredAtUtc = entry.OccurredAtUtc,
            Source = entry.Source,
            EventType = (AuditEventType)entry.EventType,
            Severity = (AuditSeverity)entry.Severity,
            Tags = unchecked((AuditTag)entry.Tags),
            TenantId = entry.TenantId,
            UserId = entry.UserId,
            UserName = entry.UserName,
            RequestId = entry.RequestId,
            CorrelationId = entry.CorrelationId,
            TraceId = entry.TraceId
        };

    internal async ValueTask<IQueryable<AuditRecord>> WindowAsync(
        string? tenantId, DateTime? from, DateTime? to, bool summary, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var rows = database.AuditRecords.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(tenantId) && !string.Equals(tenantId, actor.GetTenant(), StringComparison.OrdinalIgnoreCase))
        {
            bool granted = await permissions.HasPermissionAsync(actor.GetUserId().ToString("D"),
                AuditingPermissions.AuditTrails.ViewCrossTenant, ct).ConfigureAwait(false);
            if (!granted)
            {
                throw summary
                    ? new ForbiddenException().Localized<AuditingResources>("Error.Auditing.CrossTenantSummaryForbidden")
                    : new ForbiddenException().Localized<AuditingResources>("Error.Auditing.CrossTenantAccessForbidden");
            }

            // AuditRecords has a tenant filter. Replace it only for this authorized, exact target.
            rows = rows.IgnoreQueryFilters().Where(row => row.TenantId == tenantId);
        }

        var end = to.HasValue ? Utc(to.Value) : clock.GetUtcNow().UtcDateTime;
        var limit = Before(end, GetAuditsQueryHandler.MaxWindow);
        var start = from.HasValue ? Utc(from.Value) : Before(end, GetAuditsQueryHandler.DefaultWindow);
        if (start < limit)
        {
            start = limit;
        }

        return rows.Where(row => row.OccurredAtUtc >= start && row.OccurredAtUtc <= end);
    }

    internal static DateTime Utc(DateTime timestamp) => timestamp.Kind == DateTimeKind.Local
        ? timestamp.ToUniversalTime()
        : DateTime.SpecifyKind(timestamp, DateTimeKind.Utc);

    private static DateTime Before(DateTime end, TimeSpan duration) =>
        new(Math.Max(0, end.Ticks - duration.Ticks), DateTimeKind.Utc);
}
