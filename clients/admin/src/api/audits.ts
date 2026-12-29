import type { PagedResponse } from "@/lib/api-types"
import { apiFetch } from "@/lib/api-client"
import { segment, search } from "./transport"

export type AuditEventType = "None" | "EntityChange" | "Security" | "Activity" | "Exception";
export type AuditSeverity = "None" | "Trace" | "Debug" | "Information" | "Warning" | "Error" | "Critical";
export type AuditTag = "None" | "PiiMasked" | "OutOfQuota" | "Sampled" | "RetainedLong" | "HealthCheck" | "Authentication" | "Authorization";
export type AuditSummaryDto = {
    id: string;
    occurredAtUtc: string;
    eventType: AuditEventType;
    severity: AuditSeverity;
    tenantId?: string | null;
    userId?: string | null;
    userName?: string | null;
    traceId?: string | null;
    correlationId?: string | null;
    requestId?: string | null;
    source?: string | null;
    tags: AuditTag | number;
};
export type AuditDetailDto = AuditSummaryDto & {
    receivedAtUtc: string;
    spanId?: string | null;
    payload: unknown;
};
export type AuditSummaryAggregateDto = {
    eventsByType: Partial<Record<AuditEventType, number>>;
    eventsBySeverity: Partial<Record<AuditSeverity, number>>;
    eventsBySource: Record<string, number>;
    eventsByTenant: Record<string, number>;
};
export type ListAuditsParams = {
    pageNumber?: number;
    pageSize?: number;
    sort?: string;
    fromUtc?: string;
    toUtc?: string;
    tenantId?: string;
    userId?: string;
    eventType?: AuditEventType;
    severity?: AuditSeverity;
    source?: string;
    correlationId?: string;
    traceId?: string;
    search?: string;
};

export const AUDIT_EVENT_TYPES: AuditEventType[] = ["None", "EntityChange", "Security", "Activity", "Exception"]
export const AUDIT_SEVERITIES: AuditSeverity[] = ["None", "Trace", "Debug", "Information", "Warning", "Error", "Critical"]

function category<T extends string>(keys: T[], raw: unknown) {
  const value = String(raw)
  return (/^\d+$/.test(value) ? keys[Number(value)] : keys.find(key => key.toLowerCase() === value.toLowerCase())) ?? keys[0]
}

function event<T extends AuditSummaryDto>(data: T): T {
  return { ...data, eventType: category(AUDIT_EVENT_TYPES, data.eventType), severity: category(AUDIT_SEVERITIES, data.severity) }
}

function totals<T extends string>(keys: T[], source?: Partial<Record<T, number>>) {
  const grouped: Partial<Record<T, number>> = {}
  for (const [value, count] of Object.entries(source ?? {})) {
    if (typeof count !== "number" || !Number.isFinite(count)) continue
    const key = category(keys, value)
    grouped[key] = (grouped[key] ?? 0) + count
  }
  return grouped
}

type SummaryFilters = Pick<ListAuditsParams, "fromUtc" | "toUtc" | "tenantId">
function shared(params: SummaryFilters) {
  return { FromUtc: params.fromUtc, ToUtc: params.toUtc, TenantId: params.tenantId }
}

export async function listAudits(params: ListAuditsParams = {}): Promise<PagedResponse<AuditSummaryDto>> {
  const page = await apiFetch<PagedResponse<AuditSummaryDto>>(search("/audits/", {
    PageNumber: params.pageNumber ?? 1, PageSize: params.pageSize ?? 25,
    Sort: params.sort, ...shared(params), UserId: params.userId, EventType: params.eventType, Severity: params.severity,
    Source: params.source, CorrelationId: params.correlationId, TraceId: params.traceId, Search: params.search?.trim(),
  }))
  return { ...page, items: page.items.map(event) }
}

export async function getAudit(id: string) {
  return event(await apiFetch<AuditDetailDto>("/audits/" + segment(id)))
}

export async function getAuditSummary(params: SummaryFilters = {}): Promise<AuditSummaryAggregateDto> {
  const data = await apiFetch<Partial<AuditSummaryAggregateDto>>(search("/audits/summary", shared(params)))
  return {
    eventsByType: totals(AUDIT_EVENT_TYPES, data?.eventsByType),
    eventsBySeverity: totals(AUDIT_SEVERITIES, data?.eventsBySeverity),
    eventsBySource: data?.eventsBySource ?? {},
    eventsByTenant: data?.eventsByTenant ?? {},
  }
}
