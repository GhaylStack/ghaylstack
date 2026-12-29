using GhaylStack.Framework.Shared.Identity.Authorization;
using GhaylStack.Framework.Shared.Persistence;
using GhaylStack.Framework.Web.Operations;
using GhaylStack.Modules.Auditing.Contracts.Authorization;
using GhaylStack.Modules.Auditing.Contracts.Dtos;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditById;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditSummary;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAudits;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditsByCorrelation;
using GhaylStack.Modules.Auditing.Contracts.v1.GetAuditsByTrace;
using GhaylStack.Modules.Auditing.Contracts.v1.GetExceptionAudits;
using GhaylStack.Modules.Auditing.Contracts.v1.GetSecurityAudits;
using Mediator;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace GhaylStack.Modules.Auditing.Features.v1.GetAuditById
{
    public static class GetAuditByIdEndpoint
    {
        public static RouteHandlerBuilder MapGetAuditByIdEndpoint(this IEndpointRouteBuilder group) =>
            group.MapGet("/{id:guid}",
                static (Guid id, IMediator mediator, CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(new GetAuditByIdQuery(id), cancellationToken)))
                .RequirePermission(AuditingPermissions.AuditTrails.View)
                .DescribeOperation(
                    "GetAuditById",
                    "Get audit event by ID",
                    "Retrieve full details for a single audit event.")
                .Reports<AuditDetailDto>(200, 401, 403, 404);
    }
}

namespace GhaylStack.Modules.Auditing.Features.v1.GetAuditSummary
{
    public static class GetAuditSummaryEndpoint
    {
        public static RouteHandlerBuilder MapGetAuditSummaryEndpoint(this IEndpointRouteBuilder group) =>
            group.MapGet("/summary",
                static (
                    [AsParameters] GetAuditSummaryQuery query,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(query, cancellationToken)))
                .RequirePermission(AuditingPermissions.AuditTrails.View)
                .DescribeOperation(
                    "GetAuditSummary",
                    "Get audit summary",
                    "Retrieve aggregate counts of audit events by type, severity, source, and tenant.")
                .Reports<AuditSummaryAggregateDto>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Auditing.Features.v1.GetAudits
{
    public static class GetAuditsEndpoint
    {
        public static RouteHandlerBuilder MapGetAuditsEndpoint(this IEndpointRouteBuilder group) =>
            group.MapGet("/",
                static (
                    [AsParameters] GetAuditsQuery query,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(query, cancellationToken)))
                .RequirePermission(AuditingPermissions.AuditTrails.View)
                .DescribeOperation(
                    "GetAudits",
                    "List and search audit events",
                    "Retrieve audit events with pagination and filters.")
                .Reports<PagedResponse<AuditSummaryDto>>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Auditing.Features.v1.GetAuditsByCorrelation
{
    public static class GetAuditsByCorrelationEndpoint
    {
        public static RouteHandlerBuilder MapGetAuditsByCorrelationEndpoint(this IEndpointRouteBuilder group) =>
            group.MapGet("/by-correlation/{correlationId}",
                static (
                    string correlationId,
                    DateTime? fromUtc,
                    DateTime? toUtc,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    var message = new GetAuditsByCorrelationQuery
                    {
                        CorrelationId = correlationId,
                        FromUtc = fromUtc,
                        ToUtc = toUtc
                    };
                    return HttpReply.Ok(mediator.Send(message, cancellationToken));
                })
                .RequirePermission(AuditingPermissions.AuditTrails.View)
                .DescribeOperation(
                    "GetAuditsByCorrelation",
                    "Get audit events by correlation id",
                    "Retrieve audit events associated with a given correlation id.")
                .Reports<IEnumerable<AuditSummaryDto>>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Auditing.Features.v1.GetAuditsByTrace
{
    public static class GetAuditsByTraceEndpoint
    {
        public static RouteHandlerBuilder MapGetAuditsByTraceEndpoint(this IEndpointRouteBuilder group) =>
            group.MapGet("/by-trace/{traceId}",
                static (
                    string traceId,
                    DateTime? fromUtc,
                    DateTime? toUtc,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                {
                    var message = new GetAuditsByTraceQuery
                    {
                        TraceId = traceId,
                        FromUtc = fromUtc,
                        ToUtc = toUtc
                    };
                    return HttpReply.Ok(mediator.Send(message, cancellationToken));
                })
                .RequirePermission(AuditingPermissions.AuditTrails.View)
                .DescribeOperation(
                    "GetAuditsByTrace",
                    "Get audit events by trace id",
                    "Retrieve audit events associated with a given trace id.")
                .Reports<IEnumerable<AuditSummaryDto>>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Auditing.Features.v1.GetExceptionAudits
{
    public static class GetExceptionAuditsEndpoint
    {
        public static RouteHandlerBuilder MapGetExceptionAuditsEndpoint(this IEndpointRouteBuilder group) =>
            group.MapGet("/exceptions",
                static (
                    [AsParameters] GetExceptionAuditsQuery query,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(query, cancellationToken)))
                .RequirePermission(AuditingPermissions.AuditTrails.View)
                .DescribeOperation(
                    "GetExceptionAudits",
                    "Get exception audit events",
                    "Retrieve audit events related to exceptions.")
                .Reports<IEnumerable<AuditSummaryDto>>(200, 401, 403);
    }
}

namespace GhaylStack.Modules.Auditing.Features.v1.GetSecurityAudits
{
    public static class GetSecurityAuditsEndpoint
    {
        public static RouteHandlerBuilder MapGetSecurityAuditsEndpoint(this IEndpointRouteBuilder group) =>
            group.MapGet("/security",
                static (
                    [AsParameters] GetSecurityAuditsQuery query,
                    IMediator mediator,
                    CancellationToken cancellationToken) =>
                    HttpReply.Ok(mediator.Send(query, cancellationToken)))
                .RequirePermission(AuditingPermissions.AuditTrails.View)
                .DescribeOperation(
                    "GetSecurityAudits",
                    "Get security-related audit events",
                    "Retrieve security audit events such as login, logout, and permission denials.")
                .Reports<IEnumerable<AuditSummaryDto>>(200, 401, 403);
    }
}
