using System.Text.Json;
using GhaylStack.Framework.Core.Exceptions;
using GhaylStack.Modules.Auditing.Contracts;
using GhaylStack.Modules.Auditing.Contracts.Dtos;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditById;
using GhaylStack.Modules.Auditing.Localization;
using GhaylStack.Modules.Auditing.Persistence;
using Mediator;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GhaylStack.Modules.Auditing.Features.v1.GetAuditById;

public sealed partial class GetAuditByIdQueryHandler(
    AuditDbContext dbContext,
    ILogger<GetAuditByIdQueryHandler> logger) : IQueryHandler<GetAuditByIdQuery, AuditDetailDto>
{
    public async ValueTask<AuditDetailDto> Handle(GetAuditByIdQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var row = await dbContext.AuditRecords.AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == query.Id, cancellationToken)
            ?? throw new LocalizedKeyNotFoundException($"Audit record {query.Id} not found.")
            {
                MessageKey = "Auditing.AuditRecordNotFound",
                ResourceSource = typeof(AuditingResources),
                MessageArgs = [query.Id]
            };

        JsonElement payload;
        try
        {
            payload = JsonElement.Parse(row.PayloadJson);
        }
        catch (JsonException)
        {
            // The parser exception can include characters from the original document.
            ReportUnreadablePayload(logger, row.Id);
            payload = JsonElement.Parse("{}");
        }

        return new AuditDetailDto
        {
            Id = row.Id,
            OccurredAtUtc = row.OccurredAtUtc,
            ReceivedAtUtc = row.ReceivedAtUtc,
            EventType = (AuditEventType)row.EventType,
            Severity = (AuditSeverity)row.Severity,
            TenantId = row.TenantId,
            UserId = row.UserId,
            UserName = row.UserName,
            TraceId = row.TraceId,
            SpanId = row.SpanId,
            CorrelationId = row.CorrelationId,
            RequestId = row.RequestId,
            Source = row.Source,
            Tags = (AuditTag)row.Tags,
            Payload = payload
        };
    }

    [LoggerMessage(6201, LogLevel.Warning, "Invalid JSON in audit record {RecordId}")]
    private static partial void ReportUnreadablePayload(ILogger logger, Guid recordId);
}
