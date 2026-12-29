using System.Text.Json;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Contracts.Dtos;
using GhaylStack.Modules.Auditing.Contracts.v1.GetExceptionAudits;
using GhaylStack.Modules.Auditing.Features.v1.GetAudits;
using GhaylStack.Modules.Auditing.Persistence;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace GhaylStack.Modules.Auditing.Features.v1.GetExceptionAudits;

public sealed class GetExceptionAuditsQueryHandler(AuditDbContext dbContext)
    : IQueryHandler<GetExceptionAuditsQuery, IReadOnlyList<AuditSummaryDto>>
{
    public async ValueTask<IReadOnlyList<AuditSummaryDto>> Handle(GetExceptionAuditsQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        cancellationToken.ThrowIfCancellationRequested();
        var rows = SelectPayload(query).AsNoTracking().Where(row => row.EventType == (int)AuditEventType.Exception);
        if (query.FromUtc is { } from)
        {
            var start = AuditRead.Utc(from);
            rows = rows.Where(row => row.OccurredAtUtc >= start);
        }

        if (query.ToUtc is { } to)
        {
            var end = AuditRead.Utc(to);
            rows = rows.Where(row => row.OccurredAtUtc <= end);
        }

        if (query.Severity is { } severity)
        {
            rows = rows.Where(row => row.Severity == (byte)severity);
        }

        int take = query.Take is >= 1 and <= 200 ? query.Take.Value : 50;
        return await rows.OrderByDescending(row => row.OccurredAtUtc).Skip(Math.Max(0, query.Skip ?? 0))
            .Take(take).Select(AuditRead.Summary).ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    private IQueryable<AuditRecord> SelectPayload(GetExceptionAuditsQuery query)
    {
        string area = query.Area is { } value && value != ExceptionArea.None ? value.ToString() : string.Empty;
        string type = string.IsNullOrWhiteSpace(query.ExceptionType) ? string.Empty : query.ExceptionType;
        string location = string.IsNullOrWhiteSpace(query.RouteOrLocation) ? string.Empty : query.RouteOrLocation;
        if (area.Length == 0 && type.Length == 0 && location.Length == 0)
        {
            return dbContext.AuditRecords;
        }

        // FromSql is composed below the existing tenant filter. Match top-level fields only.
        // Prefixes here are literal, unlike the wildcard search on the general audit list.
        if (dbContext.Database.IsNpgsql())
        {
            return dbContext.AuditRecords.FromSql($"""
                SELECT * FROM audit."AuditRecords"
                WHERE ({area} = '' OR lower("PayloadJson" ->> 'area') = lower({area}))
                  AND ({type} = '' OR starts_with(lower("PayloadJson" ->> 'exceptionType'), lower({type})))
                  AND ({location} = '' OR starts_with(lower("PayloadJson" ->> 'routeOrLocation'), lower({location})))
                """);
        }

        if (dbContext.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            return dbContext.AuditRecords.FromSql($"""
                SELECT * FROM "AuditRecords"
                WHERE ({area} = '' OR lower(json_extract("PayloadJson", '$.area')) = lower({area}))
                  AND ({type} = '' OR instr(lower(json_extract("PayloadJson", '$.exceptionType')), lower({type})) = 1)
                  AND ({location} = '' OR instr(lower(json_extract("PayloadJson", '$.routeOrLocation')), lower({location})) = 1)
                """);
        }

        return dbContext.AuditRecords.Where(row => MatchInMemory(row.PayloadJson, area, type, location));
    }

    private static bool MatchInMemory(string text, string area, string type, string location)
    {
        try
        {
            using var payload = JsonDocument.Parse(text);
            var root = payload.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && (area.Length == 0 || string.Equals(Field(root, "area"), area, StringComparison.OrdinalIgnoreCase))
                && (type.Length == 0 || Field(root, "exceptionType")?.StartsWith(type, StringComparison.OrdinalIgnoreCase) == true)
                && (location.Length == 0 || Field(root, "routeOrLocation")?.StartsWith(location, StringComparison.OrdinalIgnoreCase) == true);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? Field(JsonElement root, string key) =>
        root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
